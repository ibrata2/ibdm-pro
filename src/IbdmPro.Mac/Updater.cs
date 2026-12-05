using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System.Diagnostics;
using System.Text.Json;

namespace IbdmPro.Mac;

/// <summary>"البحث عن تحديث": asks GitHub for the newest IBDM Pro release, downloads its installer and installs it
/// quietly; the installer closes the app, replaces it and starts it again (unfinished downloads continue).</summary>
public static class Updater
{
    private const string Api = "https://api.github.com/repos/ibrata2/ibdm-pro/releases/latest";
    /// <summary>Where people get IBDM Pro: the Telegram channel. (Updates themselves still come from GitHub, above.)</summary>
    public const string Page = "https://ibraprogram.netlify.app/";

    public sealed record Release(Version Version, string Tag, string SetupUrl, long Size, string Notes);

    public static Version Current => Parse(MacApp.Version);

    /// <summary>The update for this Mac: the app bundle zipped, for Apple chips (arm64) or Intel (x64).</summary>
    public static string AssetName => $"IBRA-Download-Manager-mac-{(System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64")}-app.zip";

    /// <summary>The .app this program runs from (…/IBRA Download Manager.app), or null when run outside a bundle.</summary>
    public static string? BundlePath
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('/'));
            for (var d = dir; d is not null; d = d.Parent)
                if (d.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return d.FullName;
            return null;
        }
    }

    private static Version Parse(string s)
    {
        s = s.Trim().TrimStart('v', 'V');
        return Version.TryParse(s, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);
    }

    /// <summary>The latest published release, or null when GitHub cannot be reached.</summary>
    public static async Task<Release?> LatestAsync(CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Api);
        req.Headers.TryAddWithoutValidation("User-Agent", "IBRA-Download-Manager/" + MacApp.Version);
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var resp = await Http.Client.SendAsync(req, timeout.Token);
        // A new repository has no release until its first successful build publishes one.
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException(L.F("تعذر الوصول لصفحة التحديثات ({0})", (int)resp.StatusCode));
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(timeout.Token));
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        string? url = null;
        long size = -1;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (name.Equals(AssetName, StringComparison.OrdinalIgnoreCase))
            {
                url = a.GetProperty("browser_download_url").GetString();
                size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : -1;
            }
        }
        if (url is null) return null;
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        return new Release(Parse(tag), tag, url, size, notes);
    }

    /// <summary>Quiet check when the app starts: only speaks up (tray message) when there is something new.</summary>
    private static Version? _announced;

    /// <summary>Checks 20 seconds after start, then every 6 hours. When a newer version exists: a Windows notice
    /// (click it to update) and a banner at the top of the main window — once per new version.</summary>
    public static async Task CheckInBackground()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        while (true)
        {
            try
            {
                if (Settings.Current.CheckUpdatesOnStart)
                {
                    var r = await LatestAsync();
                    if (r is not null && r.Version > Current && r.Version != _announced)
                    {
                        _announced = r.Version;
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            var app = MacApp.Instance;
                            app.Main.ShowUpdateBadge(r.Version.ToString());
                            app.Notify(L.T("يتوفر إصدار جديد من IBDM Pro"), L.F("الإصدار {0} — اضغط هنا للتحديث.", r.Version));
                        });
                    }
                }
            }
            catch (Exception e) { Log.Write($"update check: {e.Message}"); }
            await Task.Delay(TimeSpan.FromHours(6));
        }
    }

    public static void ShowWindow(Window owner)
    {
        var w = new UpdateWindow();
        if (owner.IsVisible) _ = w.ShowDialog(owner); else w.Show();
    }

    /// <summary>Downloads the installer next to the other temporary files and reports progress.</summary>
    public static async Task<string> DownloadAsync(Release r, Action<long, long, double> progress, CancellationToken ct)
    {
        var file = Path.Combine(Path.GetTempPath(), $"IBRA-Download-Manager-{r.Version}-{AssetName}");
        // The update is fetched like any download in the app: in pieces over 8 connections at once (one connection
        // to GitHub can be slow from some countries), with the plain one-connection way kept as the fallback.
        try
        {
            var info = new RequestInfo { UserAgent = "IBRA-Download-Manager/" + MacApp.Version };
            var probe = await Http.ProbeAsync(r.SetupUrl, info, ct);
            if (probe.Error is null && probe.Resumable && probe.Size > 0)
            {
                var item = new DownloadItem
                {
                    Url = probe.FinalUrl, Request = info, Folder = Path.GetTempPath(), FileName = Path.GetFileName(file),
                    TotalBytes = probe.Size, Resumable = true,
                };
                var sw = Stopwatch.StartNew();
                var run = HttpDownloader.RunAsync(item, 8, new SpeedLimiter(), ct);
                long lastBytes = 0; var lastTime = 0.0; double speed = 0;
                while (!run.IsCompleted)
                {
                    await Task.WhenAny(run, Task.Delay(400, CancellationToken.None));
                    var now = sw.Elapsed.TotalSeconds;
                    var done = item.Downloaded;
                    if (now - lastTime >= 0.4) { speed = speed == 0 ? (done - lastBytes) / (now - lastTime) : speed * 0.6 + (done - lastBytes) / (now - lastTime) * 0.4; lastBytes = done; lastTime = now; }
                    progress(done, probe.Size, speed);
                }
                await run;
                File.Move(item.PartPath, file, true);
                progress(probe.Size, probe.Size, speed);
                return file;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { Log.Write($"update in pieces: {e.Message} — trying one connection"); }

        using var req = new HttpRequestMessage(HttpMethod.Get, r.SetupUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", "IBRA-Download-Manager/" + MacApp.Version);
        using var resp = await Http.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? r.Size;
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(file + ".part"))
        {
            var buf = new byte[128 * 1024];
            long done = 0;
            var sw = Stopwatch.StartNew();
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                progress(done, total, done / Math.Max(0.2, sw.Elapsed.TotalSeconds));
            }
            if (total > 0 && done != total) throw new IOException(L.T("انقطع تحميل التحديث، حاول مرة ثانية"));
        }
        File.Move(file + ".part", file, true);
        return file;
    }

    /// <summary>Replaces the app bundle with the new one once this app has closed, then opens it again
    /// (unfinished downloads continue).</summary>
    public static void Install(string zip)
    {
        var app = BundlePath ?? throw new InvalidOperationException(L.T("تعذر تحميل التحديث"));
        var parent = Path.GetDirectoryName(app)!;
        var work = Path.Combine(Path.GetTempPath(), "ibdm-update-" + Guid.NewGuid().ToString("N")[..6]);
        var script = Path.Combine(Path.GetTempPath(), "ibdm-update.sh");
        static string Q(string s) => "'" + s.Replace("'", "'\\''") + "'";
        File.WriteAllText(script, $"""
            #!/bin/bash
            while kill -0 {Environment.ProcessId} 2>/dev/null; do sleep 0.5; done
            mkdir -p {Q(work)}
            /usr/bin/ditto -x -k {Q(zip)} {Q(work)}
            NEW=$(find {Q(work)} -maxdepth 1 -name '*.app' | head -1)
            if [ -n "$NEW" ]; then
              rm -rf {Q(app)}
              /usr/bin/ditto "$NEW" {Q(app)}
              /usr/bin/xattr -dr com.apple.quarantine {Q(app)} 2>/dev/null
            fi
            rm -rf {Q(work)} {Q(zip)}
            open {Q(app)}
            """.Replace("\r", ""));
        Process.Start("/bin/bash", [script]);
        _ = parent;
        MacApp.Instance.Quit();
    }
}

public sealed class UpdateWindow : Window
{
    private readonly StackPanel _body = new();
    private readonly CancellationTokenSource _cts = new();

    public UpdateWindow()
    {
        Look.Setup(this, L.T("التحديثات — IBDM Pro"), 520, 360);
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(24) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(Look.Logo(44));
        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Look.Text(L.T("البحث عن أحدث إصدار"), 17, Look.Ink, bold: true));
        var cur = new StackPanel { Orientation = Orientation.Horizontal };
        cur.Children.Add(Look.Text(L.T("الإصدار الحالي:"), 12, Look.Muted));
        var v = Look.Ltr(MacApp.Version, 12, Look.Muted);
        v.Margin = new Thickness(6, 0, 0, 0);
        cur.Children.Add(v);
        titles.Children.Add(cur);
        head.Children.Add(titles);
        root.Children.Add(head);
        root.Children.Add(_body);
        Content = root;
        Closed += (_, _) => _cts.Cancel();
        Opened += async (_, _) => await Check();
    }

    private void Busy(string text)
    {
        _body.Children.Clear();
        _body.Children.Add(Look.Text(text, 13, Look.Ink));
        _body.Children.Add(new ProgressBar { IsIndeterminate = true, Margin = new Thickness(0, 12, 0, 6), Height = 6, MinHeight = 6 });
    }

    private async Task Check()
    {
        Busy(L.T("جاري البحث عن تحديث…"));
        Updater.Release? r;
        try { r = await Updater.LatestAsync(_cts.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Result(L.T("تعذر البحث عن تحديث"), L.T("تأكد من اتصال الإنترنت وحاول مرة ثانية.\n") + e.Message, Look.Red, retry: true);
            return;
        }
        if (r is null || r.Version <= Updater.Current)
        {
            Result(L.T("✓ أنت تستخدم أحدث إصدار"), L.F("IBDM Pro {0} هو آخر إصدار متوفر.", MacApp.Version), Look.Green, retry: false);
            return;
        }
        Offer(r);
    }

    private void Result(string title, string text, IBrush color, bool retry)
    {
        _body.Children.Clear();
        _body.Children.Add(Look.Text(title, 15, color, bold: true));
        var t = Look.Text(text, 12.5, Look.Muted, wrap: true);
        t.Margin = new Thickness(0, 6, 0, 16);
        _body.Children.Add(t);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (retry)
        {
            var again = Look.Button(L.T("إعادة المحاولة"), Look.Icons.Refresh, false, async () => await Check());
            again.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(again);
        }
        var close = Look.Button(L.T("إغلاق"), click: Close);
        close.IsCancel = true;
        row.Children.Add(close);
        _body.Children.Add(row);
    }

    private void Offer(Updater.Release r)
    {
        _body.Children.Clear();
        _body.Children.Add(Look.Text(L.T("يتوفر إصدار جديد!"), 15, Look.Gold, bold: true));
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        line.Children.Add(Look.Text(L.T("الإصدار الجديد:"), 13, Look.Ink));
        var nv = Look.Ltr($"{r.Version}   ({Fmt.Size(r.Size).TrimStart('‎')})", 13, Look.Ink);
        nv.FontWeight = FontWeight.Bold;
        nv.Margin = new Thickness(6, 0, 0, 0);
        line.Children.Add(nv);
        _body.Children.Add(line);

        var active = MacApp.Instance.Manager.Items.Count(i => i.IsActive);
        var note = Look.Text(
            L.T("سيتم تحميل التحديث وتثبيته تلقائياً، ثم يعاد تشغيل البرنامج.") +
            (active > 0 ? L.F("\nالتحميلات الجارية ({0}) تتوقف مؤقتاً وتكمل بعد التحديث من نفس المكان.", active) : ""),
            12.5, Look.Muted, wrap: true);
        note.Margin = new Thickness(0, 10, 0, 16);
        _body.Children.Add(note);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var go = Look.Button(L.T("تحميل وتثبيت التحديث"), Look.Icons.Download, true, async () => await Install(r));
        go.IsDefault = true;
        go.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(go);
        var page = Look.Button(L.T("موقع البرامج"), Look.Icons.Link, false, () => Look.Open(Updater.Page));
        page.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(page);
        var later = Look.Button(L.T("لاحقاً"), click: Close);
        later.IsCancel = true;
        row.Children.Add(later);
        _body.Children.Add(row);
    }

    private async Task Install(Updater.Release r)
    {
        _body.Children.Clear();
        var label = Look.Text(L.F("جاري تحميل الإصدار {0}…", r.Version), 13, Look.Ink);
        var bar = new ProgressBar { Maximum = 100, Margin = new Thickness(0, 12, 0, 6), Height = 8, MinHeight = 8, Background = Look.Line };
        var stats = Look.Ltr("", 12, Look.Muted);
        _body.Children.Add(label);
        _body.Children.Add(bar);
        _body.Children.Add(stats);
        var cancel = Look.Button(L.T("إلغاء"), click: Close);
        cancel.Margin = new Thickness(0, 14, 0, 0);
        cancel.HorizontalAlignment = HorizontalAlignment.Left;
        _body.Children.Add(cancel);
        try
        {
            var setup = await Updater.DownloadAsync(r, (done, total, speed) => Dispatcher.UIThread.Post(() =>
            {
                if (total > 0) bar.Value = done * 100.0 / total;
                stats.Text = $"{Fmt.Size(done).TrimStart('‎')} / {Fmt.Size(total).TrimStart('‎')}   •   {Fmt.Speed(speed).TrimStart('‎')}";
            }), _cts.Token);
            label.Text = L.T("جاري التثبيت… سيعاد تشغيل البرنامج تلقائياً");
            bar.IsIndeterminate = true;
            await Task.Delay(600);
            Updater.Install(setup);
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Result(L.T("تعذر تحميل التحديث"), e.Message, Look.Red, retry: true);
        }
    }
}


