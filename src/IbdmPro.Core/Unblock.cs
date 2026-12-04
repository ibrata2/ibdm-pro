using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace IbdmPro.Core;

/// <summary>Opens sites that are blocked where the person lives (torrent sites in Iraq…), and only those:
/// every site is first tried directly; when it is blocked (no answer, the connection is cut, or a block page),
/// that one site is tried again through a secure DNS (DNS over HTTPS — enough for most blocks), then through the
/// person's own proxy, then through a free public proxy found and tested automatically. The way that worked is
/// remembered for that site, so open sites never go through a proxy and never get slower.</summary>
public static class Unblock
{
    public enum Route { Direct, SecureDns, Proxy }

    private sealed record Known(Route Route, string? Proxy, DateTime At);
    private sealed class State
    {
        public Dictionary<string, Known> Hosts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Proxies { get; set; } = [];
    }

    private static readonly ConcurrentDictionary<string, Known> Hosts = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> GoodProxies = [];
    private static readonly ConcurrentDictionary<string, HttpClient> ProxyClients = new();
    private static readonly ConcurrentDictionary<string, IPAddress[]> Resolved = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim FindGate = new(1, 1);
    private static bool _loaded;

    private static string StatePath => Path.Combine(Paths.AppData, "unblock.json");

    private static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = true,
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(8),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };

    private static readonly HttpClient Direct = new(Handler()) { Timeout = TimeSpan.FromSeconds(25) };

    private static readonly HttpClient SecureDns = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = true,
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(8),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        // the site's address comes from a secure DNS, not from the internet provider's (which hides blocked sites)
        ConnectCallback = async (ctx, ct) =>
        {
            var host = ctx.DnsEndPoint.Host;
            var ips = IPAddress.TryParse(host, out var ip) ? [ip] : await ResolveAsync(host, ct);
            if (ips.Length == 0) throw new HttpRequestException("secure DNS: no address for " + host);
            var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await s.ConnectAsync(ips, ctx.DnsEndPoint.Port, ct); return new NetworkStream(s, ownsSocket: true); }
            catch { s.Dispose(); throw; }
        },
    }) { Timeout = TimeSpan.FromSeconds(25) };

    /// <summary>How a site was reached last time (shown next to a search source).</summary>
    public static Route RouteOf(string url)
    {
        Load();
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && Hosts.TryGetValue(u.Host, out var k) ? k.Route : Route.Direct;
    }

    /// <summary>Sends the request (made fresh by <paramref name="make"/> for every try) the way that works for its site.</summary>
    public static async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, CancellationToken ct = default)
    {
        Load();
        var s = Settings.Current;
        var host = make().RequestUri!.Host;
        if (!s.UnblockSites) return await Direct.SendAsync(make(), HttpCompletionOption.ResponseHeadersRead, ct);

        Exception? last = null;
        // the way that worked last time (a week at most: a site can be opened again)
        if (Hosts.TryGetValue(host, out var known) && DateTime.UtcNow - known.At < TimeSpan.FromDays(7) && known.Route != Route.Direct)
        {
            var r = await TryAsync(ClientFor(known), make, ct);
            if (r.Response is not null) return r.Response;
            last = r.Error;
        }
        else
        {
            var r = await TryAsync(Direct, make, ct);
            if (r.Response is not null) { Remember(host, Route.Direct, null); return r.Response; }
            last = r.Error;
        }
        ct.ThrowIfCancellationRequested();
        Log.Write($"unblock: {host} looks blocked ({last?.Message}); trying around it");

        // 1) secure DNS
        {
            var r = await TryAsync(SecureDns, make, ct);
            if (r.Response is not null) { Remember(host, Route.SecureDns, null); return r.Response; }
            last = r.Error ?? last;
        }
        // 2) the person's own proxy
        if (!string.IsNullOrWhiteSpace(s.ProxyAddress))
        {
            var p = s.ProxyAddress.Trim();
            var r = await TryAsync(ProxyClient(p), make, ct);
            if (r.Response is not null) { Remember(host, Route.Proxy, p); return r.Response; }
            last = r.Error ?? last;
        }
        // 3) a free public proxy: the ones that worked before, then new ones found and tested now
        if (s.AutoFreeProxy)
        {
            string[] good;
            lock (GoodProxies) good = [.. GoodProxies];
            foreach (var p in good.Take(4))
            {
                var r = await TryAsync(ProxyClient(p), make, ct);
                if (r.Response is not null) { Remember(host, Route.Proxy, p); return r.Response; }
            }
            var found = await FindProxyAsync(make, ct);
            if (found is not null) { Remember(host, Route.Proxy, found.Value.Proxy); return found.Value.Response; }
        }
        throw last ?? new HttpRequestException(L.T("تعذّر فتح الموقع"));
    }

    /// <summary>Like <see cref="SendAsync"/>, reading the whole answer as text.</summary>
    public static async Task<string> GetStringAsync(string url, CancellationToken ct = default, Action<HttpRequestMessage>? setup = null)
    {
        using var resp = await SendAsync(() =>
        {
            var m = new HttpRequestMessage(HttpMethod.Get, url);
            m.Headers.TryAddWithoutValidation("User-Agent", Http.DefaultUserAgent);
            m.Headers.TryAddWithoutValidation("Accept", "application/json, application/xml, text/xml, text/html, */*");
            setup?.Invoke(m);
            return m;
        }, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    private static HttpClient ClientFor(Known k) => k.Route switch
    {
        Route.SecureDns => SecureDns,
        Route.Proxy when k.Proxy is not null => ProxyClient(k.Proxy),
        _ => Direct,
    };

    private static HttpClient ProxyClient(string proxy) => ProxyClients.GetOrAdd(proxy, p =>
    {
        var h = Handler();
        h.Proxy = new WebProxy(p.Contains("://") ? p : "http://" + p);
        h.UseProxy = true;
        h.ConnectTimeout = TimeSpan.FromSeconds(10);
        return new HttpClient(h) { Timeout = TimeSpan.FromSeconds(30) };
    });

    private readonly record struct Attempt(HttpResponseMessage? Response, Exception? Error);

    private static async Task<Attempt> TryAsync(HttpClient client, Func<HttpRequestMessage> make, CancellationToken ct, TimeSpan? limit = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limit ?? TimeSpan.FromSeconds(20));
        try
        {
            var req = make();
            var host = req.RequestUri!.Host;
            var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (LooksBlocked(host, resp))
            {
                var code = (int)resp.StatusCode;
                resp.Dispose();
                return new(null, new HttpRequestException(L.F("الموقع محجوب ({0})", code)));
            }
            return new(resp, null);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or IOException
                                      or System.Security.Authentication.AuthenticationException or SocketException)
        {
            return new(null, e is OperationCanceledException ? new TimeoutException(L.T("لا يوجد رد من الموقع")) : e);
        }
    }

    /// <summary>A block page: the answer comes from somewhere else (the provider's "this site is blocked" page),
    /// or the site is refused for legal reasons (451).</summary>
    public static bool LooksBlocked(string host, HttpResponseMessage resp)
    {
        if ((int)resp.StatusCode == 451) return true;
        var final = resp.RequestMessage?.RequestUri?.Host;
        if (final is null || final.Equals(host, StringComparison.OrdinalIgnoreCase)) return false;
        static string Root(string h) { var p = h.Split('.'); return p.Length >= 2 ? p[^2] + "." + p[^1] : h; }
        // moved to another address of its own (yts.mx → www.yts.mx) is fine; sent to a provider's page is not
        return !Root(final).Equals(Root(host), StringComparison.OrdinalIgnoreCase)
               && (IPAddress.TryParse(final, out _) || final.Contains("block", StringComparison.OrdinalIgnoreCase)
                   || final.EndsWith(".iq", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A site's addresses from a secure DNS (Cloudflare, then Google), asked by their numbers so the
    /// provider's DNS is never used.</summary>
    public static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
    {
        if (Resolved.TryGetValue(host, out var cached)) return cached;
        foreach (var url in new[] { $"https://1.1.1.1/dns-query?name={host}&type=A", $"https://8.8.8.8/resolve?name={host}&type=A", $"https://1.0.0.1/dns-query?name={host}&type=A" })
        {
            try
            {
                using var m = new HttpRequestMessage(HttpMethod.Get, url);
                m.Headers.TryAddWithoutValidation("Accept", "application/dns-json");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(8));
                using var resp = await Direct.SendAsync(m, cts.Token);
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (!doc.RootElement.TryGetProperty("Answer", out var answers)) continue;
                var ips = answers.EnumerateArray()
                    .Where(a => a.TryGetProperty("type", out var t) && t.GetInt32() == 1)
                    .Select(a => IPAddress.TryParse(a.GetProperty("data").GetString(), out var ip) ? ip : null)
                    .OfType<IPAddress>().ToArray();
                if (ips.Length == 0) continue;
                Resolved[host] = ips;
                return ips;
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { Log.Write($"secure dns {url}: {e.Message}"); }
        }
        return [];
    }

    /// <summary>Lists of free public proxies (updated by their sites every few minutes).</summary>
    private static readonly string[] ProxyLists =
    [
        "https://api.proxyscrape.com/v2/?request=displayproxies&protocol=http&timeout=6000&country=all&ssl=yes&anonymity=all",
        "https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/http.txt",
        "https://raw.githubusercontent.com/monosans/proxy-list/main/proxies/http.txt",
        "https://api.proxyscrape.com/v2/?request=displayproxies&protocol=socks5&timeout=6000&country=all",
    ];

    /// <summary>Tests free proxies with the blocked request itself (many at once) and keeps the first that works.</summary>
    private static async Task<(string Proxy, HttpResponseMessage Response)?> FindProxyAsync(Func<HttpRequestMessage> make, CancellationToken ct)
    {
        await FindGate.WaitAsync(ct);
        try
        {
            var candidates = new List<string>();
            foreach (var list in ProxyLists)
            {
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(10));
                    var text = await Direct.GetStringAsync(list, cts.Token);
                    var scheme = list.Contains("socks5") ? "socks5://" : "http://";
                    candidates.AddRange(text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Where(l => l.Contains(':') && l.Length < 40 && char.IsDigit(l[0])).Select(l => scheme + l));
                }
                catch (Exception e) when (!ct.IsCancellationRequested) { Log.Write($"proxy list: {e.Message}"); }
            }
            candidates = candidates.Distinct().OrderBy(_ => Random.Shared.Next()).Take(120).ToList();
            foreach (var batch in candidates.Chunk(24))
            {
                ct.ThrowIfCancellationRequested();
                using var found = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var tasks = batch.Select(async p =>
                {
                    try
                    {
                        var r = await TryAsync(ProxyClient(p), make, found.Token, TimeSpan.FromSeconds(9));
                        if (r.Response is null) return ((string, HttpResponseMessage)?)null;
                        if (!r.Response.IsSuccessStatusCode) { r.Response.Dispose(); return null; }
                        return (p, r.Response);
                    }
                    catch (Exception) { return null; }
                }).ToList();
                (string Proxy, HttpResponseMessage Response)? winner = null;
                while (tasks.Count > 0)
                {
                    var t = await Task.WhenAny(tasks);
                    tasks.Remove(t);
                    var r = await t;
                    if (r is null) continue;
                    if (winner is null) { winner = r; found.Cancel(); }
                    else r.Value.Item2.Dispose();
                }
                if (winner is { } w)
                {
                    lock (GoodProxies) { GoodProxies.Remove(w.Proxy); GoodProxies.Insert(0, w.Proxy); if (GoodProxies.Count > 10) GoodProxies.RemoveAt(10); }
                    Save();
                    return w;
                }
            }
            return null;
        }
        finally { FindGate.Release(); }
    }

    private static void Remember(string host, Route route, string? proxy)
    {
        if (route == Route.Direct && !Hosts.ContainsKey(host)) return; // open sites are not written down
        Hosts[host] = new Known(route, proxy, DateTime.UtcNow);
        Save();
    }

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (!File.Exists(StatePath)) return;
            var st = JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath), Json.Options);
            if (st is null) return;
            foreach (var (h, k) in st.Hosts) Hosts[h] = k;
            lock (GoodProxies) GoodProxies.AddRange(st.Proxies);
        }
        catch (Exception e) { Log.Write($"unblock load: {e.Message}"); }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Paths.AppData);
            State st;
            lock (GoodProxies) st = new State { Hosts = new(Hosts.Where(h => h.Value.Route != Route.Direct), StringComparer.OrdinalIgnoreCase), Proxies = [.. GoodProxies] };
            Json.SaveAtomic(StatePath, st);
        }
        catch (Exception e) { Log.Write($"unblock save: {e.Message}"); }
    }
}
