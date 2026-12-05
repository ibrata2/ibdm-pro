using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace IbdmPro.Core;

/// <summary>One torrent found by the search.</summary>
public sealed record TorrentResult(string Name, long Size, int Seeds, int Peers, DateTime? Date, string Kind, string Link,
    string Source, string? PageUrl = null, string? Uploader = null, bool Trusted = false, string? SourceId = null);

/// <summary>A site the torrent search asks. <see cref="Urls"/> are its addresses (mirrors), tried in order;
/// {q} in an address is the searched text. Types: archive, apibay, yts, knaben, torrentscsv, rss (RSS/Torznab,
/// for example from Jackett or Prowlarr).</summary>
public sealed class TorrentSource
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "rss";
    public List<string> Urls { get; set; } = [];
    public bool Enabled { get; set; } = true;
    public bool BuiltIn { get; set; }
    /// <summary>The address that answered last time.</summary>
    public string? ActiveUrl { get; set; }
    public string? Note { get; set; }
    /// <summary>"html" sources: a regular expression run over the search page; each match is one torrent. Named
    /// groups: name, magnet, hash, link (.torrent), page, size, seeds, peers, date, cat, uploader.</summary>
    public string? Pattern { get; set; }
    /// <summary>"html" sources whose list has no magnet (1337x…): found on the torrent's own page when it is downloaded.</summary>
    public string? DetailPattern { get; set; }
    /// <summary>The site searches badly with several words (1337x mirrors): only results whose names hold every
    /// searched word are kept (use {qw} — the longest word — in its address).</summary>
    public bool FilterWords { get; set; }

    public IEnumerable<string> Order() => ActiveUrl is { } a && Urls.Contains(a) ? Urls.Where(u => u != a).Prepend(a) : Urls;
}

/// <summary>Searches torrents on many sites at once (games, movies, series, programs, music…), like the search of
/// uTorrent/qBittorrent: each site answers on its own, blocked sites are opened through <see cref="Unblock"/>.</summary>
public static class TorrentSearch
{
    public const string ListUrl = "https://raw.githubusercontent.com/ibrata2/ibdm-pro/main/sources/torrent-sources.json";
    public static readonly string[] Kinds = ["games", "movies", "tv", "software", "music", "other"];

    public static string KindName(string kind) => kind switch
    {
        "games" => L.T("ألعاب"),
        "movies" => L.T("أفلام"),
        "tv" => L.T("مسلسلات"),
        "software" => L.T("برامج"),
        "music" => L.T("موسيقى"),
        _ => L.T("أخرى"),
    };

    public static readonly string[] Trackers =
    [
        "udp://tracker.opentrackr.org:1337/announce", "udp://open.stealth.si:80/announce", "udp://tracker.torrent.eu.org:451/announce",
        "udp://exodus.desync.com:6969/announce", "udp://open.demonii.com:1337/announce", "udp://tracker.openbittorrent.com:6969/announce",
        "udp://explodie.org:6969/announce", "udp://tracker.dler.org:6969/announce",
    ];

    public static string Magnet(string hash, string name) =>
        $"magnet:?xt=urn:btih:{hash.Trim()}&dn={Uri.EscapeDataString(name)}" + string.Concat(Trackers.Select(t => "&tr=" + Uri.EscapeDataString(t)));

    // ---------------------------------------------------------------- sources

    private static string SourcesPath => Path.Combine(Paths.AppData, "torrent-sources.json");

    public static List<TorrentSource> Defaults() =>
    [
        new() { Id = "knaben", Name = "Knaben", Type = "knaben", BuiltIn = true, Urls = ["https://api.knaben.org/v1"], Note = L.T("يجمع نتائج عدة مواقع تورنت") },
        new() { Id = "tpb", Name = "The Pirate Bay", Type = "apibay", BuiltIn = true, Urls = ["https://apibay.org"] },
        new() { Id = "1337x", Name = "1337x", Type = "html", BuiltIn = true, FilterWords = true, Urls = ["https://1337x.la/sort-search/{qw}/seeders/desc/1/", "https://1337x.to/sort-search/{qw}/seeders/desc/1/", "https://1337x.st/sort-search/{qw}/seeders/desc/1/", "https://x1337x.ws/sort-search/{qw}/seeders/desc/1/", "https://1337xx.to/sort-search/{qw}/seeders/desc/1/"], Note = L.T("برامج وأفلام وألعاب ومسلسلات"), Pattern = """
<a href="/sub/(?<cat>[a-z]+)/[^"]*" class="icon">.*?<a href="(?<page>/torrent/\d+/[^"]+)">(?<name>[^<]+)</a></td>\s*<td class="coll-2 seeds">(?<seeds>\d+)</td>\s*<td class="coll-3 leeches">(?<peers>\d+)</td>\s*<td class="coll-date">(?<date>[^<]*)</td>\s*<td class="coll-4 size[^"]*">(?<size>[^<]+)<.*?<td class="coll-5 [^"]*"><a href="/user/[^"]*">(?<uploader>[^<]*)</a>
""", DetailPattern = """
href="(?<magnet>magnet:\?[^"]+)"
""" },
        new() { Id = "bitsearch", Name = "BitSearch", Type = "html", BuiltIn = true, Urls = ["https://bitsearch.to/search?q={q}&sort=seeders", "https://bitsearch.eu/search?q={q}&sort=seeders", "https://solidtorrents.to/search?q={q}&sort=seeders"], Pattern = """
<a href="(?<page>/torrent/[0-9a-f]+)" data-listed-torrent="[0-9a-f]+"[^>]*>\s*(?<name>[^<]+?)\s*</a>.*?<span>(?<cat>[^<]*)</span>\s*</span>\s*<span class="inline-flex items-center space-x-1">\s*<i class="fas fa-download"></i>\s*<span>(?<size>[^<]+)</span>.*?fa-calendar"></i>\s*<span>(?<date>[^<]+)</span>.*?data-swarm-field="seeders">(?<seeds>\d+)<.*?data-swarm-field="leechers">(?<peers>\d+)<.*?href="(?<magnet>magnet:\?[^"]+)"
""" },
        new() { Id = "limetorrents", Name = "LimeTorrents", Type = "rss", BuiltIn = true, Urls = ["https://www.limetorrents.fun/searchrss/{q}/", "https://www.limetorrents.lol/searchrss/{q}/", "https://www.limetorrents.info/searchrss/{q}/"] },
        new() { Id = "torrentdownloads", Name = "TorrentDownloads", Type = "rss", BuiltIn = true, Urls = ["https://www.torrentdownloads.pro/rss.xml?type=search&search={q+}", "https://www.torrentdownloads.me/rss.xml?type=search&search={q+}"] },
        new() { Id = "bt4g", Name = "BT4G", Type = "rss", BuiltIn = true, Urls = ["https://bt4gprx.com/search?q={q}&page=rss", "https://bt4g.org/search?q={q}&page=rss"], Note = L.T("يبحث بشبكة DHT") },
        new() { Id = "rutor", Name = "Rutor", Type = "html", BuiltIn = true, Urls = ["https://rutor.info/search/0/0/100/2/{q}", "https://rutor.is/search/0/0/100/2/{q}"], Note = L.T("روسي — ألعاب وأفلام وبرامج كثيرة"), Pattern = """
<tr class="(?:gai|tum)"><td>[^<]*</td><td colspan\s*=\s*"2">.*?href="magnet:\?xt=urn:btih:(?<hash>[0-9a-fA-F]{40})[^"]*".*?<a href="(?<page>/torrent/[^"]+)">(?<name>[^<]+)</a></td>\s*(?:<td align="right">[^<]*<img[^>]*>\s*</td>\s*)?<td align="right">(?<size>[^<]+)</td><td align="center"><span class="green"><img[^>]*/>&nbsp;(?<seeds>\d+)</span>&nbsp;<img[^>]*/><span class="red">&nbsp;(?<peers>\d+)</span>
""" },
        new() { Id = "yts", Name = "YTS", Type = "yts", BuiltIn = true, Urls = ["https://movies-api.accel.li", "https://yts.lt", "https://yts.pw", "https://yts.mx"], Note = L.T("أفلام") },
        new() { Id = "torrentscsv", Name = "Torrents-CSV", Type = "torrentscsv", BuiltIn = true, Urls = ["https://torrents-csv.com"] },
        new() { Id = "nyaa", Name = "Nyaa", Type = "rss", BuiltIn = true, Urls = ["https://nyaa.si/?page=rss&q={q}&c=0_0&f=0"], Note = L.T("أنمي") },
        new() { Id = "archive", Name = "Internet Archive", Type = "archive", BuiltIn = true, Urls = ["https://archive.org"] },
    ];

    public static List<TorrentSource> LoadSources()
    {
        try
        {
            if (File.Exists(SourcesPath) && JsonSerializer.Deserialize<List<TorrentSource>>(File.ReadAllText(SourcesPath), Json.Options) is { Count: > 0 } list)
            {
                // sources that came with a newer version of the app, and new addresses/patterns of the built-in ones
                var defaults = Defaults();
                Merge(list, defaults);
                list.Sort((a, b) => Index(defaults, a.Id).CompareTo(Index(defaults, b.Id)));
                return list;
            }
        }
        catch (Exception e) { Log.Write($"torrent sources: {e.Message}"); }
        return Defaults();
    }

    private static int Index(List<TorrentSource> defaults, string id) => defaults.FindIndex(d => d.Id == id) is >= 0 and var i ? i : int.MaxValue;

    public static void SaveSources(List<TorrentSource> list)
    {
        try { Directory.CreateDirectory(Paths.AppData); Json.SaveAtomic(SourcesPath, list); }
        catch (Exception e) { Log.Write($"torrent sources save: {e.Message}"); }
    }

    /// <summary>"تحديث المصادر": reads the online list of sources (new sites, new addresses of known sites), adds
    /// them, then tries every source and keeps the address that answers. Returns (added, working, total).</summary>
    public static async Task<(int Added, int Working, int Total)> UpdateSourcesAsync(List<TorrentSource> list, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var added = 0;
        try
        {
            progress?.Report(L.T("جاري جلب قائمة المصادر الجديدة…"));
            var online = JsonSerializer.Deserialize<List<TorrentSource>>(await Unblock.GetStringAsync(ListUrl, ct), Json.Options) ?? [];
            added = Merge(list, online);
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { Log.Write($"torrent source list: {e.Message}"); }
        // the built-in ones too (a source deleted by mistake comes back disabled)
        foreach (var d in Defaults().Where(d => list.All(s => s.Id != d.Id))) { d.Enabled = false; list.Add(d); }

        var working = 0;
        var i = 0;
        await Parallel.ForEachAsync(list, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = ct }, async (s, c) =>
        {
            progress?.Report(L.F("فحص المصادر… {0}/{1}", Interlocked.Increment(ref i), list.Count));
            if (await ProbeAsync(s, c)) Interlocked.Increment(ref working);
        });
        SaveSources(list);
        return (added, working, list.Count);
    }

    /// <summary>Adds new sources and new addresses from <paramref name="online"/>; keeps the person's choices.</summary>
    public static int Merge(List<TorrentSource> list, IEnumerable<TorrentSource> online)
    {
        var added = 0;
        foreach (var o in online.Where(o => o.Id.Length > 0 && o.Urls.Count > 0))
        {
            var mine = list.FirstOrDefault(s => s.Id == o.Id);
            if (mine is null) { o.BuiltIn = true; list.Add(o); added++; continue; }
            foreach (var u in o.Urls.Where(u => !mine.Urls.Contains(u))) mine.Urls.Add(u);
            if (mine.BuiltIn)
            {
                mine.Type = o.Type;
                mine.Name = o.Name;
                mine.Note = o.Note ?? mine.Note;
                mine.Pattern = o.Pattern ?? mine.Pattern;
                mine.DetailPattern = o.DetailPattern ?? mine.DetailPattern;
                mine.FilterWords = o.FilterWords;
            }
        }
        return added;
    }

    /// <summary>Finds an address of the source that answers a search; false when none does.</summary>
    public static async Task<bool> ProbeAsync(TorrentSource s, CancellationToken ct)
    {
        foreach (var url in s.Order().ToList())
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(60));
                await AskAsync(s, url, "linux", cts.Token);
                s.ActiveUrl = url;
                return true;
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { Log.Write($"probe {s.Name} {url}: {e.Message}"); }
        }
        return false;
    }

    // ---------------------------------------------------------------- search

    /// <summary>Asks every enabled source at once; <paramref name="onSource"/> is called as each one answers
    /// (with its results, or the reason it failed).</summary>
    public static async Task SearchAsync(string query, IReadOnlyList<TorrentSource> sources, Action<TorrentSource, List<TorrentResult>?, string?> onSource, CancellationToken ct)
    {
        await Task.WhenAll(sources.Where(s => s.Enabled).Select(s => Task.Run(async () =>
        {
            string? error = null;
            foreach (var url in s.Order().ToList())
            {
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(75));
                    var results = await AskAsync(s, url, query, cts.Token);
                    s.ActiveUrl = url;
                    onSource(s, results, null);
                    return;
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    error = e is OperationCanceledException ? L.T("لا يوجد رد من الموقع") : e.Message;
                    Log.Write($"torrent search {s.Name} {url}: {e.Message}");
                }
            }
            if (!ct.IsCancellationRequested) onSource(s, null, error ?? L.T("لا يوجد عنوان"));
        }, ct)));
    }

    private static async Task<List<TorrentResult>> AskAsync(TorrentSource s, string url, string q, CancellationToken ct)
    {
        var results = await AskRawAsync(s, url, q, ct);
        if (s.FilterWords) results = results.Where(r => HasAllWords(r.Name, q)).ToList();
        return results.Select(r => r with { SourceId = s.Id }).ToList();
    }

    private static string[] Words(string s) =>
        Regex.Split(s.ToLowerInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToArray();

    public static bool HasAllWords(string name, string q)
    {
        var have = Words(name).ToHashSet();
        return Words(q).All(have.Contains);
    }

    /// <summary>The address with the searched text in it: {q} (as in a link), {q+} (spaces as +), {q-} (spaces as -).</summary>
    public static string Expand(string url, string q) =>
        url.Replace("{q}", Uri.EscapeDataString(q))
           .Replace("{q+}", string.Join("+", q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString)))
           .Replace("{qw}", Uri.EscapeDataString(Words(q).OrderByDescending(w => w.Length).FirstOrDefault() ?? q))
           .Replace("{q-}", string.Join("-", q.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString)));

    private static string Origin(string url) => Uri.TryCreate(url.Replace("{", "").Replace("}", ""), UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : "";

    private static async Task<List<TorrentResult>> AskRawAsync(TorrentSource s, string url, string q, CancellationToken ct)
    {
        var e = Uri.EscapeDataString(q);
        string Base() => url.TrimEnd('/');
        switch (s.Type)
        {
            case "apibay":
                return ParseApiBay(await Unblock.GetStringAsync($"{Base()}/q.php?q={e}&cat=0", ct), s.Name);
            case "yts":
                return ParseYts(await Unblock.GetStringAsync($"{Base()}/api/v2/list_movies.json?query_term={e}&limit=50&sort_by=seeds", ct), s.Name);
            case "torrentscsv":
                return ParseTorrentsCsv(await Unblock.GetStringAsync($"{Base()}/service/search?q={e}&size=60", ct), s.Name);
            case "archive":
                return ParseArchive(await Unblock.GetStringAsync(
                    $"{Base()}/advancedsearch.php?q={Uri.EscapeDataString($"({q}) AND mediatype:(movies OR software OR audio OR texts)")}" +
                    "&fl[]=identifier&fl[]=title&fl[]=item_size&fl[]=mediatype&fl[]=downloads&fl[]=publicdate&sort[]=downloads+desc&rows=60&output=json", ct), s.Name, Base());
            case "knaben":
            {
                var body = JsonSerializer.Serialize(new
                {
                    search_type = "100%", search_field = "title", query = q, order_by = "seeders", order_direction = "desc",
                    size = 80, hide_unsafe = true, hide_xxx = true,
                });
                using var resp = await Unblock.SendAsync(() =>
                {
                    var m = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
                    m.Headers.TryAddWithoutValidation("User-Agent", Http.DefaultUserAgent);
                    return m;
                }, ct);
                resp.EnsureSuccessStatusCode();
                return ParseKnaben(await resp.Content.ReadAsStringAsync(ct), s.Name);
            }
            case "html":
                return ParseHtml(await Unblock.GetStringAsync(Expand(url, q), ct), s.Pattern ?? "", s.Name, Origin(url));
            default: // rss / torznab
                return ParseRss(await Unblock.GetStringAsync(Expand(url, q), ct), s.Name, Origin(url));
        }
    }

    // ---------------------------------------------------------------- parsers (public for the tests)

    private static string Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? v.GetRawText() : ""
            : "";

    private static long Num(JsonElement o, string name) =>
        long.TryParse(Str(o, name).Split('.')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1;

    private static DateTime? Unix(long s) => s > 0 ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime : null;

    private static DateTime? Date(string s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    public static List<TorrentResult> ParseApiBay(string json, string source)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<TorrentResult>();
        foreach (var t in doc.RootElement.EnumerateArray())
        {
            var hash = Str(t, "info_hash");
            if (hash.Length < 32 || hash.Trim('0').Length == 0) continue; // "No results returned"
            var cat = (int)Num(t, "category");
            if (cat is >= 500 and < 600) continue; // adult
            var name = Str(t, "name");
            var status = Str(t, "status");
            var id = Str(t, "id");
            list.Add(new TorrentResult(name, Num(t, "size"), (int)Num(t, "seeders"), (int)Num(t, "leechers"), Unix(Num(t, "added")),
                Classify(name, cat switch
                {
                    >= 100 and < 200 => "music",
                    205 or 208 or 212 => "tv",
                    >= 200 and < 300 => "movies",
                    >= 300 and < 400 => "software",
                    >= 400 and < 500 => "games",
                    _ => null,
                }),
                Magnet(hash, name), source, id.Length > 0 ? $"https://thepiratebay.org/description.php?id={id}" : null,
                Str(t, "username"), status is "vip" or "trusted" or "helper" or "moderator" or "supermod"));
        }
        return list;
    }

    public static List<TorrentResult> ParseYts(string json, string source)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<TorrentResult>();
        if (!doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("movies", out var movies) || movies.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var m in movies.EnumerateArray())
        {
            var title = Str(m, "title_long") is { Length: > 0 } tl ? tl : Str(m, "title");
            if (!m.TryGetProperty("torrents", out var ts) || ts.ValueKind != JsonValueKind.Array) continue;
            foreach (var t in ts.EnumerateArray())
            {
                var name = $"{title} [{Str(t, "quality")} {Str(t, "type")}]".Replace(" ]", "]");
                list.Add(new TorrentResult(name, Num(t, "size_bytes"), (int)Num(t, "seeds"), (int)Num(t, "peers"),
                    Unix(Num(t, "date_uploaded_unix")) ?? Date(Str(t, "date_uploaded")), "movies", Magnet(Str(t, "hash"), name), source, Str(m, "url"), "YTS", true));
            }
        }
        return list;
    }

    public static List<TorrentResult> ParseTorrentsCsv(string json, string source)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var arr = root.ValueKind == JsonValueKind.Array ? root : root.TryGetProperty("torrents", out var t) ? t : default;
        var list = new List<TorrentResult>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var x in arr.EnumerateArray())
        {
            var name = Str(x, "name");
            var hash = Str(x, "infohash");
            if (hash.Length < 32) continue;
            list.Add(new TorrentResult(name, Num(x, "size_bytes"), (int)Num(x, "seeders"), (int)Num(x, "leechers"), Unix(Num(x, "created_unix")),
                Classify(name, null), Magnet(hash, name), source));
        }
        return list;
    }

    public static List<TorrentResult> ParseKnaben(string json, string source)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<TorrentResult>();
        if (!doc.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array) return list;
        foreach (var h in hits.EnumerateArray())
        {
            var name = Str(h, "title");
            var link = Str(h, "magnetUrl") is { Length: > 0 } mg ? mg
                : Str(h, "hash") is { Length: >= 32 } hash ? Magnet(hash, name)
                : Str(h, "link");
            if (name.Length == 0 || link.Length == 0) continue;
            var tracker = Str(h, "tracker");
            var kind = KnabenKind(h);
            if (kind == "adult") continue;
            list.Add(new TorrentResult(name, Num(h, "bytes"), (int)Num(h, "seeders"), (int)Num(h, "peers"), Date(Str(h, "date")),
                Classify(name, kind), link, tracker.Length > 0 ? $"{source} · {tracker}" : source, Str(h, "details") is { Length: > 0 } d ? d : null));
        }
        return list;
    }

    private static string? KnabenKind(JsonElement h)
    {
        // Knaben's categories: 1xxxxxx audio, 2xxxxxx TV, 3xxxxxx movies, 4001000 PC games, 4xxxxxx software,
        // 5xxxxxx adult (left out), 6xxxxxx anime
        if (!h.TryGetProperty("categoryId", out var c)) return null;
        var ids = c.ValueKind == JsonValueKind.Array ? c.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetInt64() : 0).ToList()
                : c.ValueKind == JsonValueKind.Number ? [c.GetInt64()] : [];
        foreach (var id in ids)
        {
            if (id == 4001000) return "games";
            switch (id / 1_000_000)
            {
                case 1: return "music";
                case 2: return "tv";
                case 3: return "movies";
                case 4: return "software";
                case 5: return "adult";
                case 6: return "tv";
            }
        }
        return null;
    }

    public static List<TorrentResult> ParseArchive(string json, string source, string baseUrl = "https://archive.org")
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<TorrentResult>();
        if (!doc.RootElement.TryGetProperty("response", out var r) || !r.TryGetProperty("docs", out var docs)) return list;
        foreach (var d in docs.EnumerateArray())
        {
            var id = Str(d, "identifier");
            if (id.Length == 0) continue;
            var title = Str(d, "title") is { Length: > 0 } t ? t : id;
            var kind = Str(d, "mediatype") switch { "movies" => "movies", "software" => "software", "audio" or "etree" => "music", _ => "other" };
            list.Add(new TorrentResult(title, Num(d, "item_size"), -1, -1, Date(Str(d, "publicdate")), Classify(title, kind),
                $"{baseUrl}/download/{id}/{id}_archive.torrent", source, $"{baseUrl}/details/{id}", "Internet Archive", true));
        }
        return list;
    }

    /// <summary>RSS of torrent sites and Torznab (Jackett/Prowlarr): title, link or enclosure, seeders and size from
    /// the site's own fields or torznab:attr.</summary>
    public static List<TorrentResult> ParseRss(string xml, string source, string origin = "")
    {
        // some sites add their ads after the feed: only the feed itself is read
        var start = xml.IndexOf("<rss", StringComparison.OrdinalIgnoreCase);
        var end = xml.LastIndexOf("</rss>", StringComparison.OrdinalIgnoreCase);
        if (start >= 0 && end > start) xml = xml[start..(end + 6)];
        var doc = XDocument.Parse(xml);
        var list = new List<TorrentResult>();
        foreach (var item in doc.Descendants().Where(e => e.Name.LocalName == "item"))
        {
            string? Field(string n) => item.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
            string? Attr(string n) => item.Elements().FirstOrDefault(e => e.Name.LocalName == "attr" && (string?)e.Attribute("name") == n)?.Attribute("value")?.Value;
            var title = System.Net.WebUtility.HtmlDecode(Field("title") ?? "");
            var category = Field("category");
            if (IsAdult(category)) continue;
            var enclosure = (string?)item.Elements().FirstOrDefault(e => e.Name.LocalName == "enclosure")?.Attribute("url");
            var description = Field("description") ?? "";
            var rawLink = Field("link") ?? "";
            var hash = Field("infoHash") ?? Field("info_hash") ?? Attr("infohash")
                ?? (enclosure is not null && Regex.Match(enclosure, @"\b([0-9a-fA-F]{40})\b") is { Success: true } hm ? hm.Groups[1].Value : null);
            var magnet = Attr("magneturl") ?? (rawLink.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) ? rawLink : null)
                ?? (Regex.Match(description, "magnet:\\?[^\"'<\\s]+") is { Success: true } dm ? System.Net.WebUtility.HtmlDecode(dm.Value) : null);
            string Abs(string u) => u.StartsWith('/') && origin.Length > 0 ? origin + u : u;
            var link = magnet ?? (hash is { Length: >= 32 } ? Magnet(hash, title) : null) ?? enclosure
                ?? (rawLink.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) || rawLink.Contains("/download", StringComparison.OrdinalIgnoreCase) ? Abs(rawLink) : null) ?? "";
            if (title.Length == 0 || link.Length == 0) continue;
            var sizeText = Attr("size") ?? Field("size") ?? (string?)item.Elements().FirstOrDefault(e => e.Name.LocalName == "enclosure")?.Attribute("length");
            long size = long.TryParse(sizeText, out var n) ? n : ParseSize(sizeText) is > 0 and var ps ? ps : ParseSize(Regex.Replace(description, "<[^>]+>", " "));
            int Int(string? v) => int.TryParse(v, out var x) ? x : -1;
            var seeds = Int(Field("seeders") ?? Attr("seeders"));
            var peers = Int(Field("leechers") ?? Attr("peers"));
            if (seeds < 0 && Regex.Match(description, @"Seed(?:s|ers)?:?\s*(\d+)", RegexOptions.IgnoreCase) is { Success: true } sm) seeds = int.Parse(sm.Groups[1].Value);
            if (peers < 0 && Regex.Match(description, @"Leech(?:s|ers)?:?\s*(\d+)", RegexOptions.IgnoreCase) is { Success: true } lm) peers = int.Parse(lm.Groups[1].Value);
            var trusted = Field("trusted") is "Yes";
            var page = (Field("comments") is { } cm && cm.StartsWith("http") ? cm : null) ?? (Field("guid") is { } g && g.StartsWith("http") && !g.Contains("/download") ? g : null)
                       ?? (rawLink.Length > 0 && !rawLink.StartsWith("magnet:") && Abs(rawLink) != link ? Abs(rawLink) : null);
            list.Add(new TorrentResult(title, size, seeds, peers, Date(Field("pubDate") ?? ""), Classify(title, CategoryWord(category)),
                link, source, page, null, trusted));
        }
        return list;
    }

    /// <summary>Search pages of sites without RSS or an API: <paramref name="pattern"/> finds each torrent (see
    /// <see cref="TorrentSource.Pattern"/>). Patterns live in the online sources list, so a site that changes its
    /// page is fixed there, without a new version of the app.</summary>
    public static List<TorrentResult> ParseHtml(string html, string pattern, string source, string origin)
    {
        var list = new List<TorrentResult>();
        if (pattern.Length == 0) return list;
        var re = new Regex(pattern, RegexOptions.Singleline | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(5));
        string Clean(string v) => System.Net.WebUtility.HtmlDecode(Regex.Replace(v, "<[^>]+>", "")).Trim();
        string Abs(string u) => u.StartsWith("//") ? "https:" + u : u.StartsWith('/') ? origin + u : u;
        foreach (Match m in re.Matches(html))
        {
            string G(string n) => m.Groups[n] is { Success: true } g ? g.Value : "";
            var name = Clean(G("name"));
            if (name.Length == 0 || IsAdult(G("cat"))) continue;
            var hash = G("hash");
            var magnet = System.Net.WebUtility.HtmlDecode(G("magnet"));
            if (hash.Length == 0 && Regex.Match(magnet, "btih:([0-9a-zA-Z]{32,40})") is { Success: true } bm) hash = bm.Groups[1].Value;
            // a magnet made again with the real name and good trackers (some sites put only their own name/tracker)
            var link = hash.Length >= 32 ? Magnet(hash, name) : magnet.Length > 0 ? magnet : G("link") is { Length: > 0 } l ? Abs(System.Net.WebUtility.HtmlDecode(l)) : "";
            var page = G("page") is { Length: > 0 } p ? Abs(System.Net.WebUtility.HtmlDecode(p)) : null;
            if (link.Length == 0 && page is null) continue;
            int Int(string v) => int.TryParse(Clean(v).Replace(",", ""), out var x) ? x : -1;
            var sizeText = Clean(G("size"));
            var size = long.TryParse(sizeText, out var n) ? n : ParseSize(sizeText);
            list.Add(new TorrentResult(name, size, Int(G("seeds")), Int(G("peers")), Date(Clean(G("date"))), Classify(name, CategoryWord(Clean(G("cat")))),
                link, source, page, Clean(G("uploader")) is { Length: > 0 } u ? u : null));
        }
        return list;
    }

    /// <summary>For results without a magnet in the list (1337x…): opens the torrent's page and takes it from there.</summary>
    public static async Task<string?> ResolveAsync(TorrentResult r, IEnumerable<TorrentSource> sources, CancellationToken ct = default)
    {
        if (r.Link.Length > 0) return r.Link;
        if (r.PageUrl is null) return null;
        var s = sources.FirstOrDefault(x => x.Id == r.SourceId);
        var html = await Unblock.GetStringAsync(r.PageUrl, ct);
        var re = new Regex(s?.DetailPattern ?? "href=\"(?<magnet>magnet:\\?[^\"]+)\"", RegexOptions.Singleline | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(5));
        var m = re.Match(html);
        if (!m.Success) return null;
        var magnet = System.Net.WebUtility.HtmlDecode(m.Groups["magnet"].Value);
        var hash = m.Groups["hash"] is { Success: true } h ? h.Value : Regex.Match(magnet, "btih:([0-9a-zA-Z]{32,40})") is { Success: true } bm ? bm.Groups[1].Value : "";
        if (hash.Length >= 32) return Magnet(hash, r.Name);
        if (magnet.Length > 0) return magnet;
        return m.Groups["link"] is { Success: true } l && l.Value.Length > 0 ? (l.Value.StartsWith('/') ? Origin(r.PageUrl) + l.Value : l.Value) : null;
    }

    private static bool IsAdult(string? category) =>
        category is { Length: > 0 } c && (c.Contains("xxx", StringComparison.OrdinalIgnoreCase) || c.Contains("adult", StringComparison.OrdinalIgnoreCase)
                                          || c.Contains("porn", StringComparison.OrdinalIgnoreCase) || c.Contains("hentai", StringComparison.OrdinalIgnoreCase));

    private static string? CategoryWord(string? c)
    {
        if (string.IsNullOrEmpty(c)) return null;
        c = c.ToLowerInvariant();
        return c.Contains("game") ? "games" : c.Contains("tv") || c.Contains("series") ? "tv" : c.Contains("movie") || c.Contains("anime") ? "movies"
            : c.Contains("software") || c.Contains("app") || c.Contains("pc") ? "software" : c.Contains("music") || c.Contains("audio") ? "music" : null;
    }

    /// <summary>"1.4 GiB", "700 MB" → bytes.</summary>
    public static long ParseSize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return -1;
        var m = Regex.Match(s, @"([\d.,]+)\s*([KMGT]?)i?B", RegexOptions.IgnoreCase);
        if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return -1;
        var p = "KMGT".IndexOf(char.ToUpperInvariant(m.Groups[2].Value.FirstOrDefault('B'))) + 1;
        return (long)(v * Math.Pow(1024, p));
    }

    private static readonly Regex TvName = new(@"\bS\d{1,2}\s?E\d{1,3}\b|\bS\d{1,2}\b.*\b(Complete|Season)\b|\bSeason\s?\d|\bComplete Series\b|الموسم|الحلقة", RegexOptions.IgnoreCase);
    private static readonly Regex GameName = new(@"\b(FitGirl|DODI|ElAmigos|CODEX|PLAZA|EMPRESS|RUNE|TENOKE|SKIDROW|RELOADED|CPY|GOG|Repack|DLCs?|PS[2345]|PSP|Xbox|Switch|NSP|XCI|Game of the Year|GOTY)\b", RegexOptions.IgnoreCase);
    private static readonly Regex SoftName = new(@"\b(x64|x86|Portable|Activat\w*|Crack\w*|Keygen|Pre-?Activated|Windows|macOS|Adobe|Office|Setup|Multilingual|Pro\s+v?\d|v\d+(\.\d+)+)\b", RegexOptions.IgnoreCase);
    private static readonly Regex MovieName = new(@"\b(2160p|1080p|720p|480p|4K|UHD|BluRay|BDRip|BRRip|WEB-?DL|WEBRip|HDRip|DVDRip|HDTV|x264|x265|H\.?26[45]|HEVC|XviD)\b", RegexOptions.IgnoreCase);
    private static readonly Regex MusicName = new(@"\b(FLAC|MP3|320\s?kbps|Discography|Album|OST|Soundtrack)\b", RegexOptions.IgnoreCase);

    /// <summary>Game, movie, series, program, music or other — from the site's own category when it has one,
    /// else from the usual words in torrent names.</summary>
    public static string Classify(string name, string? hint)
    {
        if (hint == "tv" && !TvName.IsMatch(name) && MovieName.IsMatch(name) && Regex.IsMatch(name, @"\b(19|20)\d\d\b")) return "movies";
        if (hint is "tv" or "games" or "music") return hint;
        if (TvName.IsMatch(name)) return "tv";
        if (hint is not null && hint != "other") return hint == "software" && GameName.IsMatch(name) ? "games" : hint;
        if (GameName.IsMatch(name)) return "games";
        if (MovieName.IsMatch(name)) return "movies";
        if (MusicName.IsMatch(name)) return "music";
        if (SoftName.IsMatch(name)) return "software";
        return hint ?? "other";
    }
}
