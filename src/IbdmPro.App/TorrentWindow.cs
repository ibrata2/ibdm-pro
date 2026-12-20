using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using IbdmPro.Core;

namespace IbdmPro.App;

/// <summary>"إضافة تورنت" (like uTorrent): a .torrent file (from a site, from Windows, or chosen here) or a magnet link.
/// Shows the torrent's name, size and files (tick the ones to download), where it is saved, and starts it.</summary>
public sealed class TorrentWindow : Window
{
    private readonly DownloadManager _manager;
    private readonly TextBox _link = Ui.Input();
    private readonly TextBox _folder = Ui.Input();
    private CancellationTokenSource? _fetch;
    private readonly TextBlock _status = Ui.Text("", 12.5, Theme.Muted, wrap: TextWrapping.Wrap);
    private readonly TextBlock _name = Ui.Text("", 15, Theme.Ink, bold: true, wrap: TextWrapping.Wrap);
    private readonly TextBlock _size = Ui.Text("", 12.5, Theme.Muted, wrap: TextWrapping.Wrap);
    private readonly StackPanel _files = new();
    private readonly StackPanel _result = new() { Visibility = Visibility.Collapsed };
    private readonly CheckBox _startNow = Ui.Check(L.T("ابدأ التحميل الآن"), true);
    private readonly Button _download;
    private readonly List<(CheckBox Box, TorrentFileEntry File)> _checks = [];
    private string? _source;   // a magnet link or the saved .torrent file
    private TorrentSummary? _summary;
    private string? _pageUrl;
    private DownloadItem? _edit; // «اختيار الملفات» of a torrent already in the list

    public static void Open(CaptureRequest? req = null)
    {
        var app = IbdmApp.Instance;
        var owner = app.Main is { IsVisible: true } ? app.Main : null;
        var w = new TorrentWindow(app.Manager) { Owner = owner };
        if (req is not null)
        {
            w._pageUrl = req.PageUrl;
            w._link.Text = req.Url;
            w.Loaded += async (_, _) => await w.ReadAsync(req);
        }
        w.Show();
        Ui.ForceFront(w);
    }

    /// <summary>«اختيار الملفات»: the files of a torrent already in the list, to tick or untick while it downloads
    /// (like uTorrent's file list).</summary>
    public static void Edit(DownloadItem item)
    {
        var app = IbdmApp.Instance;
        var owner = app.Main is { IsVisible: true } ? app.Main : null;
        var w = new TorrentWindow(app.Manager) { Owner = owner, _edit = item };
        w.Title = L.T("اختيار الملفات");
        w._link.Text = item.Url;
        w._link.IsReadOnly = true;
        w._folder.Text = item.Folder;
        w._folder.IsEnabled = false;
        w._startNow.Visibility = Visibility.Collapsed;
        if (w._download.Content is StackPanel sp && sp.Children.OfType<TextBlock>().LastOrDefault() is { } label) label.Text = L.T("حفظ الاختيار");
        else w._download.Content = L.T("حفظ الاختيار");
        w.Loaded += (_, _) => w.LoadEdit();
        w.Show();
        Ui.ForceFront(w);
    }

    private void LoadEdit()
    {
        var item = _edit!;
        _source = item.Url;
        _summary = Torrents.FilesOf(item);
        if (_summary is not null) ShowInfo(_summary.Name, "", _summary.Files);
        else if (Torrents.IsMagnet(item.Url))
        {
            ShowInfo(item.FileName, L.T("جاري جلب قائمة الملفات من الشبكة…"), []);
            _ = FetchFilesAsync(item.Url);
        }
        else _status.Text = L.T("تعذّرت قراءة التورنت: ") + item.Url;
    }

    /// <summary>For --snapshot: the window showing a torrent's files, as after reading a .torrent file.</summary>
    internal static TorrentWindow Preview(DownloadManager manager, string link, TorrentSummary summary, int unticked)
    {
        var w = new TorrentWindow(manager);
        w._link.Text = link;
        w._source = link;
        w._summary = summary;
        w.ShowInfo(summary.Name, "", summary.Files);
        foreach (var c in w._checks.TakeLast(unticked)) c.Box.IsChecked = false;
        w.UpdateSize();
        return w;
    }

    private TorrentWindow(DownloadManager manager)
    {
        Closed += (_, _) => _fetch?.Cancel();
        _manager = manager;
        Ui.Setup(this, L.T("إضافة تورنت"), 640, 560);
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(Ui.Text(L.T("تحميل تورنت"), 16, Theme.Ink, bold: true));
        var hint = Ui.Text(L.T("الصق رابط magnet، أو رابط ملف .torrent، أو اختر ملف تورنت من الحاسبة. ويمكنك اختيار الملفات التي تريدها فقط."), 12, Theme.Muted, wrap: TextWrapping.Wrap);
        hint.Margin = new Thickness(0, 4, 0, 12);
        root.Children.Add(hint);

        root.Children.Add(Ui.Label(L.T("رابط magnet أو ملف التورنت")));
        var linkRow = new DockPanel();
        var read = Ui.Button(L.T("قراءة"), "", Theme.Button, async () => await ReadAsync(new CaptureRequest { Kind = "torrent", Url = _link.Text.Trim() }));
        read.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(read, Dock.Right);
        var pick = Ui.Button(L.T("اختيار ملف…"), "", Theme.Button, async () =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = L.T("ملفات التورنت") + " (*.torrent)|*.torrent" };
            if (d.ShowDialog(this) == true) { _link.Text = d.FileName; await ReadAsync(new CaptureRequest { Kind = "torrent", Url = d.FileName }); }
        });
        pick.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(pick, Dock.Right);
        linkRow.Children.Add(pick);
        linkRow.Children.Add(read);
        _link.FlowDirection = FlowDirection.LeftToRight;
        linkRow.Children.Add(_link);
        root.Children.Add(linkRow);
        try
        {
            var clip = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
            if (Torrents.IsMagnet(clip)) _link.Text = clip;
        }
        catch (Exception) { }

        _status.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(_status);

        var info = new StackPanel();
        info.Children.Add(_name);
        _size.Margin = new Thickness(0, 4, 0, 0);
        info.Children.Add(_size);
        var card = Ui.Card(info);
        card.Margin = new Thickness(0, 12, 0, 0);
        _result.Children.Add(card);

        // the files inside (tick the ones to download)
        var filesHead = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
        var all = Ui.Button(L.T("تحديد الكل"), "", Theme.ToolButton, () => { foreach (var c in _checks) c.Box.IsChecked = true; });
        var none = Ui.Button(L.T("إلغاء الكل"), "", Theme.ToolButton, () => { foreach (var c in _checks) c.Box.IsChecked = false; });
        DockPanel.SetDock(none, Dock.Right);
        DockPanel.SetDock(all, Dock.Right);
        filesHead.Children.Add(none);
        filesHead.Children.Add(all);
        filesHead.Children.Add(Ui.Label(L.T("الملفات")));
        _result.Children.Add(filesHead);
        _result.Children.Add(new Border
        {
            BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 4, 8, 4),
            Child = new ScrollViewer { Content = _files, MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        });

        _result.Children.Add(Ui.Label(L.T("يُحفظ في المجلد")));
        var folderRow = new DockPanel();
        var browse = Ui.Button(L.T("تغيير…"), "", Theme.Button, () =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = L.T("اختر مجلد الحفظ") };
            if (Directory.Exists(_folder.Text)) d.InitialDirectory = _folder.Text;
            if (d.ShowDialog(this) == true) _folder.Text = d.FolderName;
        });
        browse.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(browse, Dock.Right);
        folderRow.Children.Add(browse);
        _folder.FlowDirection = FlowDirection.LeftToRight;
        _folder.Text = Path.Combine(Settings.Current.DownloadRoot, "Torrents");
        folderRow.Children.Add(_folder);
        _result.Children.Add(folderRow);
        _startNow.Margin = new Thickness(0, 8, 0, 0);
        _result.Children.Add(_startNow);
        root.Children.Add(_result);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        _download = Ui.Button(L.T("بدء التحميل"), "", Theme.PrimaryButton, Add);
        _download.IsEnabled = false;
        var close = Ui.Button(L.T("إغلاق"), style: Theme.Button, click: Close);
        close.IsCancel = true;
        close.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(_download);
        row.Children.Add(close);
        root.Children.Add(row);
        Content = root;
    }

    /// <summary>Reads what the link or file is: a magnet link is used as it is (its files come from the network
    /// once it starts); a .torrent from a site is downloaded first (with the site's cookies).</summary>
    private async Task ReadAsync(CaptureRequest req)
    {
        var url = req.Url.Trim().Trim('"');
        _download.IsEnabled = false;
        _result.Visibility = Visibility.Collapsed;
        try
        {
            if (Torrents.IsMagnet(url))
            {
                _source = url;
                _summary = null;
                ShowInfo(Torrents.MagnetName(url), L.T("جاري جلب قائمة الملفات من الشبكة… تكدر تنتظر حتى تختار الملفات، أو تبدي التحميل هسه وتنزل كلها."), []);
                _ = FetchFilesAsync(url);
                return;
            }
            string file;
            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                _status.Text = L.T("جاري تحميل ملف التورنت…");
                // through a secure DNS or a proxy when the site is blocked
                var info = req.ToRequestInfo();
                using var resp = await Unblock.SendAsync(() => Http.Request(url, info));
                resp.EnsureSuccessStatusCode();
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                var name = FileNames.Clean(req.FileName is { Length: > 0 } n ? Path.GetFileName(n) : FileNames.FromUrl(resp.RequestMessage?.RequestUri?.ToString() ?? url) ?? "file", "file");
                if (!name.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)) name += ".torrent";
                Directory.CreateDirectory(Torrents.FilesDir);
                file = FileNames.Unique(Path.Combine(Torrents.FilesDir, name));
                await File.WriteAllBytesAsync(file, bytes);
            }
            else if (File.Exists(url)) file = Torrents.Keep(url);
            else { _status.Text = L.T("الصق رابط magnet أو رابط ملف تورنت، أو اختر ملف."); return; }

            _summary = Torrents.Read(file);
            if (_summary is null) { _status.Text = L.T("هذا الملف ليس ملف تورنت صالحاً."); return; }
            _source = file;
            ShowInfo(_summary.Name, Fmt.Size(_summary.Size) + "  •  " + L.F("{0} ملف", _summary.Files.Count), _summary.Files);
        }
        catch (Exception e)
        {
            _status.Text = L.T("تعذّرت قراءة التورنت: ") + e.Message;
        }
    }

    /// <summary>A magnet link has no file list of its own: it is fetched from the people sharing the torrent,
    /// then the files are shown to tick the ones to download.</summary>
    private async Task FetchFilesAsync(string magnet)
    {
        _fetch?.Cancel();
        var cts = _fetch = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try
        {
            var file = await Torrents.FetchMetadataAsync(magnet, cts.Token);
            if (_source != magnet || !IsVisible) return;
            var s = Torrents.Read(file) ?? throw new InvalidDataException();
            _summary = s;
            ShowInfo(s.Name, Fmt.Size(s.Size) + "  •  " + L.F("{0} ملف", s.Files.Count), s.Files);
        }
        catch (Exception e)
        {
            if (_source != magnet || _summary is not null || !IsVisible) return;
            Log.Write($"torrent files: {e.Message}");
            _size.Text = L.T("ما وصلت قائمة الملفات (ماكو أحد يشارك هذا التورنت هسه). تكدر تبدي التحميل وتنزل كل الملفات.");
            _files.Children.Clear();
        }
    }

    private void ShowInfo(string name, string size, IReadOnlyList<TorrentFileEntry> files)
    {
        _status.Text = "";
        _name.Text = name;
        _size.Text = size;
        _files.Children.Clear();
        _checks.Clear();
        if (files.Count == 0) _files.Children.Add(Ui.Text(L.T("جاري جلب قائمة الملفات…"), 12.5, Theme.Muted));
        foreach (var f in files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            var box = Ui.Check($"{f.Path}   ({Fmt.Size(f.Length)})", true);
            box.FlowDirection = FlowDirection.LeftToRight;
            box.Margin = new Thickness(0, 3, 0, 3);
            box.Checked += (_, _) => UpdateSize();
            box.Unchecked += (_, _) => UpdateSize();
            _checks.Add((box, f));
            _files.Children.Add(box);
        }
        PreTick();
        _result.Visibility = Visibility.Visible;
        _download.IsEnabled = true;
    }

    private void UpdateSize()
    {
        if (_summary is null) return;
        var chosen = _checks.Where(c => c.Box.IsChecked == true).ToList();
        _size.Text = Fmt.Size(chosen.Sum(c => c.File.Length)) + "  •  " + L.F("{0} من {1} ملف", chosen.Count, _checks.Count);
        _download.IsEnabled = chosen.Count > 0;
    }

    /// <summary>Ticks the files as they should start: a torrent already in the list shows the files chosen for it;
    /// a magnet link that names its files (so=5,18) has only those ticked.</summary>
    private void PreTick()
    {
        if (_checks.Count == 0) return;
        var target = _edit ?? Existing();
        if (target is not null)
        {
            var skip = new HashSet<string>(target.TorrentSkip ?? [], StringComparer.OrdinalIgnoreCase);
            foreach (var c in _checks) c.Box.IsChecked = !skip.Contains(c.File.Path);
        }
        else if (_source is not null && Torrents.IsMagnet(_source) && Torrents.MagnetSelectOnly(_source) is { } only
                 && _checks.Any(c => only.Contains(c.File.Index)))
            foreach (var c in _checks) c.Box.IsChecked = only.Contains(c.File.Index);
        UpdateSize();
    }

    /// <summary>The same torrent when it is already in the list (adding it again would download it twice).</summary>
    private DownloadItem? Existing()
    {
        var hash = _summary?.InfoHash ?? (_source is not null && Torrents.IsMagnet(_source) ? Torrents.MagnetHash(_source) : null);
        if (hash is null) return null;
        return _manager.Items.FirstOrDefault(i => i.Kind == DownloadKind.Torrent && !i.Removed
            && (string.Equals(i.TorrentHash, hash, StringComparison.OrdinalIgnoreCase)
                || (Torrents.IsMagnet(i.Url) && string.Equals(Torrents.MagnetHash(i.Url), hash, StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>Saves the ticked files to a torrent already in the list and applies them at once: unticked files
    /// stop, newly ticked ones start (a finished torrent starts again for them).</summary>
    private void ApplyTo(DownloadItem item)
    {
        if (_checks.Count == 0) { Close(); return; }
        item.TorrentSkip = _checks.Where(c => c.Box.IsChecked != true).Select(c => c.File.Path).ToList();
        item.TorrentHash ??= _summary?.InfoHash;
        var wanted = _checks.Where(c => c.Box.IsChecked == true).Sum(c => c.File.Length);
        if (wanted > 0) item.TotalBytes = wanted;
        _ = Torrents.ApplySelectionAsync(item);
        if (item.Status == DownloadStatus.Completed && item.Downloaded < wanted)
        {
            item.Status = DownloadStatus.Paused;
            _manager.Resume(item);
        }
        _manager.Save();
        Close();
    }

    private void Add()
    {
        if (_source is null) return;
        if ((_edit ?? Existing()) is { } already) { ApplyTo(already); return; }
        var folder = _folder.Text.Trim();
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) { _status.Text = e.Message; return; }
        var name = _summary?.Name ?? Torrents.MagnetName(_source);
        var biggest = _summary?.Files.OrderByDescending(f => f.Length).FirstOrDefault()?.Path ?? name;
        var item = new DownloadItem
        {
            Kind = DownloadKind.Torrent, Url = _source, PageUrl = _pageUrl, FileName = FileNames.Clean(name, "torrent"), Folder = folder,
            TotalBytes = _summary is null ? -1 : _checks.Where(c => c.Box.IsChecked == true).Sum(c => c.File.Length),
            TorrentSkip = _checks.Where(c => c.Box.IsChecked != true).Select(c => c.File.Path).ToList(),
            TorrentHash = _summary?.InfoHash, Category = Settings.Current.CategoryFor(biggest).Name,
        };
        _manager.Add(item, start: _startNow.IsChecked == true);
        IbdmApp.Instance.Main.Select(item); // shows it in «التورنت»
        IbdmApp.Instance.Tray?.Notify(L.T("بدأ تحميل التورنت"), name, null);
        Close();
    }
}
