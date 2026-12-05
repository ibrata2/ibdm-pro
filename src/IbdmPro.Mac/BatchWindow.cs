using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace IbdmPro.Mac;

/// <summary>Many downloads at once: paste many links (files, video pages, YouTube playlists), or pick videos from one
/// playlist; one quality for all the videos, one queue for everything.</summary>
public sealed class BatchWindow : Window
{
    private readonly DownloadManager _manager;
    private readonly TextBox _links = Look.Input(ltr: true);
    private readonly ComboBox _quality = new() { MinWidth = 170 };
    private readonly ComboBox _queue = new() { MinWidth = 160 };
    private readonly CheckBox _startNow;
    private readonly TextBlock _status = Look.Text("", 12.5, Look.Muted, wrap: true);
    private readonly StackPanel _entries = new();
    private readonly Button _add;
    private readonly string? _playlistUrl;
    private CancellationTokenSource? _cts;

    private static readonly (string Key, string Text)[] Qualities =
    [
        ("best", "أفضل جودة متوفرة"), ("1080", "1080p"), ("720", "720p"), ("480", "480p"), ("audio", "صوت فقط (MP3)"),
    ];

    /// <summary>Paste many links.</summary>
    public static void ShowLinks(Window? owner, DownloadManager manager, string? text = null) => Present(new BatchWindow(manager, null).WithText(text), owner);

    /// <summary>Choose videos from a YouTube playlist.</summary>
    public static void ShowPlaylist(Window? owner, DownloadManager manager, string url) => Present(new BatchWindow(manager, url), owner);

    private static void Present(Window w, Window? owner)
    {
        if (owner is { IsVisible: true }) _ = w.ShowDialog(owner); else w.Show();
    }

    private BatchWindow WithText(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text)) _links.Text = text;
        return this;
    }

    internal BatchWindow(DownloadManager manager, string? playlistUrl)
    {
        _manager = manager;
        _playlistUrl = playlistUrl;
        Look.Setup(this, playlistUrl is null ? L.T("روابط متعددة") : L.T("قائمة تشغيل"), 640, 640);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinHeight = 420;

        var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        var head = Look.Text(playlistUrl is null ? L.T("تحميل روابط متعددة") : L.T("تحميل قائمة تشغيل"), 16, Look.Ink, bold: true);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        var hint = Look.Text(playlistUrl is null
            ? L.T("الصق الروابط، كل رابط في سطر (ملفات، صفحات فيديو، أو قوائم تشغيل يوتيوب). يمكنك لصق نص كامل وسيستخرج البرنامج الروابط منه.")
            : L.T("اختر الفيديوهات التي تريدها من القائمة."), 12, Look.Muted, wrap: true);
        hint.Margin = new Thickness(0, 4, 0, 10);
        DockPanel.SetDock(hint, Dock.Top);
        root.Children.Add(hint);

        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var options = new WrapPanel();
        var qBox = new StackPanel { Margin = new Thickness(0, 0, 14, 6) };
        qBox.Children.Add(Look.Label(L.T("جودة الفيديوهات")));
        _quality.ItemsSource = Qualities.Select(q => L.T(q.Text)).ToList();
        _quality.SelectedIndex = 0;
        qBox.Children.Add(_quality);
        options.Children.Add(qBox);
        var queueBox = new StackPanel { Margin = new Thickness(0, 0, 14, 6) };
        queueBox.Children.Add(Look.Label(L.T("قائمة الانتظار")));
        _queue.ItemsSource = Settings.Current.Queues.Select(q => q.Name).ToList();
        _queue.SelectedIndex = 0;
        queueBox.Children.Add(_queue);
        options.Children.Add(queueBox);
        bottom.Children.Add(options);
        _startNow = Look.Check(L.T("ابدأ التحميل الآن (وإلا تُضاف إلى القائمة متوقفة)"), true);
        bottom.Children.Add(_startNow);
        _status.Margin = new Thickness(0, 8, 0, 0);
        bottom.Children.Add(_status);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        _add = Look.Button(L.T("إضافة"), Look.Icons.Plus, true, async () => await AddAllAsync());
        _add.IsDefault = playlistUrl is not null;
        var close = Look.Button(L.T("إغلاق"), click: Close);
        close.IsCancel = true;
        row.Children.Add(_add);
        row.Children.Add(close);
        bottom.Children.Add(row);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        if (playlistUrl is null)
        {
            _links.AcceptsReturn = true;
            _links.TextWrapping = TextWrapping.NoWrap;
            _links.VerticalContentAlignment = VerticalAlignment.Top;
            _links.MinHeight = 200;
            Opened += async (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(_links.Text)) return;
                try
                {
                    var clip = await Look.GetClipboard(this);
                    if (Links(clip).Count > 0) _links.Text = string.Join(Environment.NewLine, Links(clip));
                }
                catch (Exception) { }
            };
            root.Children.Add(_links);
        }
        else
        {
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 6) };
            tools.Children.Add(Look.Button(L.T("تحديد الكل"), click: () => SetAll(true)));
            tools.Children.Add(Look.Button(L.T("إلغاء التحديد"), click: () => SetAll(false)));
            DockPanel.SetDock(tools, Dock.Top);
            root.Children.Add(tools);
            root.Children.Add(new Border
            {
                BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Background = Look.Card,
                Child = new ScrollViewer { Content = _entries, Padding = new Thickness(8) },
            });
            Opened += async (_, _) => await LoadPlaylistAsync();
        }
        Content = root;
        Closed += (_, _) => _cts?.Cancel();
    }

    /// <summary>Every http(s) link in a piece of text (one per line, or inside other text).</summary>
    public static List<string> Links(string text) =>
        Regex.Matches(text ?? "", @"https?://[^\s""'<>]+", RegexOptions.IgnoreCase).Select(m => m.Value.TrimEnd('.', ',', ')', ']', '»', '،')).Distinct().ToList();

    private void SetAll(bool on)
    {
        foreach (var c in _entries.Children.OfType<CheckBox>()) c.IsChecked = on;
    }

    private async Task LoadPlaylistAsync()
    {
        _add.IsEnabled = false;
        _status.Text = L.T("جاري قراءة قائمة التشغيل…");
        _cts = new CancellationTokenSource();
        try
        {
            var pl = await YtDlp.GetPlaylistAsync(_playlistUrl!, new RequestInfo(), _cts.Token);
            Title = pl.Title;
            var i = 0;
            foreach (var e in pl.Entries)
            {
                i++;
                var text = $"{i}. {e.Title}" + (e.Duration > 0 ? $"  ({TimeSpan.FromSeconds(e.Duration):h\\:mm\\:ss})".Replace("(0:", "(") : "");
                _entries.Children.Add(new CheckBox { Content = text, Tag = e, IsChecked = true, Margin = new Thickness(0, 2, 0, 2) });
            }
            _status.Text = L.F("{0} — {1} فيديو", pl.Title, pl.Entries.Count);
            _add.IsEnabled = pl.Entries.Count > 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { _status.Text = e.Message; }
    }

    private async Task AddAllAsync()
    {
        _add.IsEnabled = false;
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var quality = Qualities[Math.Max(0, _quality.SelectedIndex)].Key;
        var queue = _queue.SelectedItem as string ?? Settings.DefaultQueueName;
        var start = _startNow.IsChecked == true;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int added = 0, failed = 0;
        var problems = new List<string>();
        try
        {
            if (_playlistUrl is not null)
            {
                foreach (var e in _entries.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (YtDlp.PlaylistEntry)c.Tag!))
                {
                    AddOne(MediaItem(e.Url, e.Title, quality, queue, used), start);
                    added++;
                }
            }
            else
            {
                var links = Links(_links.Text ?? "");
                for (var n = 0; n < links.Count; n++)
                {
                    ct.ThrowIfCancellationRequested();
                    var url = links[n];
                    _status.Text = L.F("جاري فحص الرابط {0} من {1}…", n + 1, links.Count);
                    try
                    {
                        if (YtDlp.IsPlaylistUrl(url) && !url.Contains("v=", StringComparison.Ordinal) || url.Contains("/playlist?", StringComparison.OrdinalIgnoreCase))
                        {
                            var pl = await YtDlp.GetPlaylistAsync(url, new RequestInfo(), ct);
                            foreach (var e in pl.Entries) { AddOne(MediaItem(e.Url, e.Title, quality, queue, used), start); added++; }
                            continue;
                        }
                        var probe = await Http.ProbeAsync(url, new RequestInfo(), ct);
                        if (probe.Error is null && !probe.LooksLikeWebPage)
                        {
                            AddOne(FileItem(probe, url, queue, used), start);
                            added++;
                            continue;
                        }
                        var media = await YtDlp.GetInfoAsync(url, new RequestInfo(), ct);
                        AddOne(MediaItem(media.Url, media.Title, quality, queue, used), start);
                        added++;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception e)
                    {
                        failed++;
                        problems.Add($"{url} — {e.Message}");
                    }
                }
            }
            MacApp.Instance.Main.Sync(true);
            _status.Text = L.F("تمت إضافة {0} تحميل.", added) + (failed > 0 ? " " + L.F("تعذر {0}:", failed) + Environment.NewLine + string.Join(Environment.NewLine, problems.Take(8)) : "");
            if (failed == 0 && added > 0) { await Task.Delay(900); Close(); }
        }
        catch (OperationCanceledException) { }
        finally { _add.IsEnabled = true; }
    }

    private void AddOne(DownloadItem item, bool start)
    {
        if (start) _manager.Enqueue(item);
        else _manager.Add(item, false);
    }

    private static DownloadItem MediaItem(string url, string title, string quality, string queue, HashSet<string> used)
    {
        var s = Settings.Current;
        var audio = quality == "audio";
        var cat = s.CategoryNamed(audio ? "صوتيات" : "فيديو") ?? s.CategoryFor(audio ? "a.mp3" : "a.mp4");
        var folder = s.FolderFor(cat);
        var name = UniqueName(folder, FileNames.Clean(title, "video") + (audio ? ".mp3" : ".mp4"), used);
        return new DownloadItem
        {
            Kind = DownloadKind.Media, Url = url, PageUrl = url, FileName = name, Folder = folder, Category = cat.Name, QueueName = queue,
            FormatSpec = YtDlp.SpecFor(quality), AudioOnly = audio, AudioFormat = audio ? "mp3" : null, TotalBytes = -1,
            Quality = audio ? "MP3" : quality == "best" ? L.T("أفضل جودة") : quality + "p",
        };
    }

    private static DownloadItem FileItem(ProbeResult probe, string url, string queue, HashSet<string> used)
    {
        var s = Settings.Current;
        var name = FileNames.Clean(probe.FileName);
        var cat = s.CategoryFor(name);
        var folder = s.FolderFor(cat);
        return new DownloadItem
        {
            Kind = DownloadKind.File, Url = probe.FinalUrl, SourceUrl = url != probe.FinalUrl ? url : null, PageUrl = url, FileName = UniqueName(folder, name, used), Folder = folder, Category = cat.Name,
            QueueName = queue, TotalBytes = probe.Size, Resumable = probe.Resumable,
        };
    }

    private static string UniqueName(string folder, string name, HashSet<string> used)
    {
        var inList = MacApp.Instance.Manager.Items.Select(i => Path.Combine(i.Folder, i.FileName)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var path = FileNames.Unique(Path.Combine(folder, name), p => File.Exists(p) || File.Exists(p + ".ibdmpart") || inList.Contains(p) || used.Contains(p));
        used.Add(path);
        return Path.GetFileName(path);
    }
}
