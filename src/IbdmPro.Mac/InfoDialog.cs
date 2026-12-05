using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace IbdmPro.Mac;

/// <summary>Where downloads arrive from the browser or "Add link".</summary>
public static class Capture
{
    public static void Handle(CaptureRequest req)
    {
        if (IsTorrent(req)) { TorrentWindow.Open(req); return; }
        if (req.Kind is "media" or "audio" || Settings.Current.ShowInfoBeforeDownload) { InfoDialog.Open(req); return; }
        _ = Quick(req);
    }

    /// <summary>"Show file info before downloading" is off: check the link and start straight away.</summary>
    private static async Task Quick(CaptureRequest req)
    {
        var probe = await Http.ProbeAsync(req.Url, req.ToRequestInfo());
        if (probe.Error is not null || probe.LooksLikeWebPage) { InfoDialog.Open(req); return; }
        if (IsTorrent(probe)) { TorrentWindow.Open(req); return; }
        var s = Settings.Current;
        var name = FileNames.Clean(string.IsNullOrWhiteSpace(req.FileName) ? probe.FileName : Path.GetFileName(req.FileName));
        var cat = s.CategoryFor(name);
        var item = new DownloadItem
        {
            Kind = DownloadKind.File, Url = probe.FinalUrl, PageUrl = req.PageUrl, Request = req.ToRequestInfo(),
            FileName = name, TotalBytes = probe.Size, Resumable = probe.Resumable, Category = cat.Name, Folder = s.FolderFor(cat), QueueName = req.QueueName,
        };
        MacApp.Instance.Manager.Add(item, start: true);
        MacApp.Instance.Notify(L.T("بدأ التحميل"), $"{name} — {Fmt.Size(probe.Size)}");
    }

    /// <summary>A magnet link or a .torrent file (clicked on a download site): it goes to the torrent window.</summary>
    public static bool IsTorrent(CaptureRequest req) =>
        req.Kind == "torrent" || Torrents.IsMagnet(req.Url) || Torrents.IsTorrentFile(req.FileName ?? "")
        || string.Equals(req.Mime, "application/x-bittorrent", StringComparison.OrdinalIgnoreCase)
        || (Uri.TryCreate(req.Url, UriKind.Absolute, out var u) && Torrents.IsTorrentFile(u.AbsolutePath))
        || (!req.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Torrents.IsTorrentFile(req.Url) && File.Exists(req.Url));

    public static bool IsTorrent(ProbeResult p) =>
        Torrents.IsTorrentFile(p.FileName ?? "") || (p.ContentType ?? "").Contains("bittorrent", StringComparison.OrdinalIgnoreCase);
}


/// <summary>"معلومات الملف": shown before every download. It checks the link and shows the name, size and type,
/// lets the person pick the folder and category, and for videos lists every available quality with its size
/// (plus audio only), then starts now or adds the download for later.</summary>
public sealed class InfoDialog : Window
{
    private readonly CaptureRequest _req;
    private readonly CancellationTokenSource _cts = new();
    private readonly Settings _s = Settings.Current;

    private readonly StackPanel _body = new();
    private readonly PathIcon _headIcon = new() { Width = 24, Height = 24 };
    private readonly Border _headTile = new() { Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Background = Look.AccentSoft };
    private readonly TextBlock _headTitle = Look.Text(L.T("جاري فحص الرابط…"), 16, bold: true);
    private readonly TextBlock _headSub = Look.Text("", 12, Look.Muted);
    private readonly Button _start, _later;

    private readonly TextBox _name = Look.Input();
    private readonly TextBox _folder = Look.Input(ltr: true);
    private readonly ComboBox _queue = new() { MinWidth = 150 };
    private readonly CheckBox _remember = Look.Check(L.T("تذكر هذا المجلد لهذا النوع من الملفات"), false);
    private readonly TextBlock _space = Look.Text("", 12, Look.Gold, wrap: true);
    private readonly TextBlock _sizeValue = Look.Ltr("", 13);
    private readonly TextBlock _freeValue = Look.Ltr("", 12, Look.Muted);
    private readonly TextBlock _freeLabel = Look.Text("", 12, Look.Muted);
    private readonly TextBlock _typeValue = Look.Text("", 13);
    private readonly WrapPanel _categories = new();
    private Category _category;
    private bool _folderEdited;
    private bool _preview;
    private string? _megaKey, _megaLink;

    private ProbeResult? _probe;
    private string? _directFile;
    private bool _preferAudio;
    private MediaInfo? _media;
    private MediaOption? _option;

    private InfoDialog(CaptureRequest req)
    {
        _req = req;
        Look.Setup(this, L.T("IBDM Pro — معلومات الملف"), 600, 600);
        MinHeight = 360;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        _category = _s.CategoryFor(req.FileName ?? FileNames.FromUrl(req.Url) ?? "");
        _sizeValue.FontWeight = FontWeight.Bold;

        _start = Look.Button(L.T("بدء التحميل"), Look.Icons.Download, true, () => Finish(true));
        _later = Look.Button(L.T("إضافة إلى قائمة الانتظار"), Look.Icons.Clock, click: () => Finish(false));
        _start.IsEnabled = _later.IsEnabled = false;
        _start.IsDefault = true;
        var cancel = Look.Button(L.T("إلغاء"), click: Close);
        cancel.IsCancel = true;

        _headTile.Child = _headIcon;
        _headIcon.HorizontalAlignment = HorizontalAlignment.Center;
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_headTile, Dock.Left);
        head.Children.Add(_headTile);
        var titles = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(_headTitle);
        titles.Children.Add(_headSub);
        head.Children.Add(titles);
        SetHeadIcon(_category);

        Reset();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(_start);
        buttons.Children.Add(_later);
        buttons.Children.Add(cancel);
        var root = new StackPanel { Margin = new Thickness(18, 16) };
        root.Children.Add(head);
        root.Children.Add(_body);
        root.Children.Add(buttons);
        var credit = Look.Text(L.T("IBDM Pro — برمجة و تطوير ابراهيم الخزرجي"), 11, Look.Muted);
        credit.Margin = new Thickness(0, 8, 0, 0);
        credit.Opacity = 0.7;
        root.Children.Add(credit);
        Content = new ScrollViewer { Content = root, MaxHeight = 760 };

        _folder.TextChanged += (_, _) => UpdateSpace();
        _folder.KeyDown += (_, _) => _folderEdited = true;
        _name.TextChanged += (_, _) => UpdateSpace();
        Closed += (_, _) => _cts.Cancel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Opened += async (_, _) => { if (!_preview) await LoadAsync(); };
    }

    /// <summary>For the build's snapshots: the dialog already filled with a checked file or video.</summary>
    public static InfoDialog Preview(CaptureRequest req, ProbeResult? probe, MediaInfo? media)
    {
        var d = new InfoDialog(req) { _preview = true, _probe = probe, _media = media };
        if (media is not null) d.ShowMedia(); else d.ShowFile();
        return d;
    }

    public static void Open(CaptureRequest req)
    {
        var d = new InfoDialog(req);
        d.Show();
        d.Activate();
    }

    // ---------- checking the link ----------

    private async Task LoadAsync()
    {
        var info = _req.ToRequestInfo();
        var ct = _cts.Token;
        try
        {
            var megaLink = new[] { _req.Url, _req.PageUrl }.FirstOrDefault(Mega.IsFileLink);
            if (megaLink is not null)
            {
                _headTitle.Text = L.T("جاري قراءة ملف MEGA…");
                _headSub.Text = "mega.nz";
                var mega = await Mega.GetFileAsync(Http.Client, megaLink, ct);
                var check = await Http.ProbeAsync(mega.DownloadUrl, new RequestInfo(), ct);
                _megaKey = Mega.Parse(megaLink)!.Value.Key;
                _megaLink = megaLink;
                _probe = new ProbeResult { FinalUrl = mega.DownloadUrl, FileName = mega.Name, Size = mega.Size, Resumable = check.Error is null && check.Resumable, ContentType = "application/octet-stream" };
                ShowFile();
                return;
            }
            if (Mega.IsFolderLink(_req.Url) || Mega.IsFolderLink(_req.PageUrl))
            {
                ShowError(L.T("روابط مجلدات MEGA غير مدعومة حالياً. افتح المجلد على MEGA، وانسخ رابط الملف الذي تريده (Share link) وألصقه هنا."));
                return;
            }
            // A song playing on a music site (Suno…): its own file, named after the song as the site shows it.
            if (_req.Kind == "audio" && _req.Url.StartsWith("http"))
            {
                _probe = await Http.ProbeAsync(_req.Url, info, ct);
                if (_probe.Error is null && !_probe.LooksLikeWebPage) { ShowFile(); return; }
                _probe = null;
            }
            // Suno: yt-dlp refuses the site, but every song is a plain MP3 named by the id in its page address.
            var sunoFile = Suno.FileUrl(_req.Url) ?? Suno.FileUrl(_req.PageUrl);
            if (sunoFile is not null)
            {
                _headSub.Text = "suno.com";
                _probe = await Http.ProbeAsync(sunoFile, info, ct);
                if (_probe.Error is null && !_probe.LooksLikeWebPage)
                {
                    if (string.IsNullOrWhiteSpace(_req.FileName))
                    {
                        var page = new[] { _req.Url, _req.PageUrl }.FirstOrDefault(u => u is not null && u.Contains("/song/", StringComparison.OrdinalIgnoreCase));
                        var song = page is null ? null : await Suno.NameAsync(Http.Client, page, ct);
                        if (song is not null) _req.FileName = FileNames.Clean(song) + ".mp3";
                    }
                    ShowFile();
                    return;
                }
                // Suno keeps the MP3 for paying members now; the song's video is public: take its sound.
                var video = Suno.VideoUrl(sunoFile)!;
                var check = await Http.ProbeAsync(video, info, ct);
                if (check.Error is null && !check.LooksLikeWebPage)
                {
                    var song = Path.GetFileNameWithoutExtension(_req.FileName ?? "");
                    if (string.IsNullOrWhiteSpace(song))
                    {
                        var page = new[] { _req.Url, _req.PageUrl }.FirstOrDefault(u => u is not null && u.Contains("/song/", StringComparison.OrdinalIgnoreCase));
                        song = (page is null ? null : await Suno.NameAsync(Http.Client, page, ct)) ?? "Suno " + Path.GetFileNameWithoutExtension(new Uri(video).AbsolutePath);
                    }
                    _req.FileName = null;
                    _probe = null;
                    _preferAudio = true;
                    _media = new MediaInfo { Title = song, Url = video, Site = "Suno" };
                    _media.Options.Add(new MediaOption { AudioOnly = true, AudioFormat = "mp3", Ext = "mp3", FormatSpec = "best", Label = L.T("صوت فقط — MP3") });
                    _media.Options.Add(new MediaOption { AudioOnly = true, AudioFormat = "m4a", Ext = "m4a", FormatSpec = "best", Label = L.T("صوت فقط — M4A (الجودة الأصلية)") });
                    _media.Options.Add(new MediaOption { Ext = "mp4", FormatSpec = "best", Size = check.Size, Label = L.T("فيديو الأغنية — MP4"), DirectUrl = video });
                    ShowMedia();
                    return;
                }
                ShowError(_probe.Error is { } err && err.Contains("403") ? L.T("سونو صار يحمي ملفات الأغاني ويسمح بتحميلها فقط من زر التحميل مالته (وحسب عدد التحميلات المتاح باشتراكك). اضغط زر التحميل ⬇ بصفحة الأغنية في سونو، والبرنامج يلتقط التحميل من المتصفح ويكمله.") : _probe.Error ?? L.T("لم يتم العثور على فيديو يمكن تحميله في هذه الصفحة."));
                return;
            }
            if (_req.Kind is "media" or "audio")
            {
                // A video on a page: the page address gives yt-dlp every quality (YouTube, Facebook…);
                // otherwise the stream itself (m3u8/mp4); otherwise download the file as it is.
                string? lastError = null;
                var sources = new[] { _req.PageUrl, _req.Url }.Where(u => !string.IsNullOrEmpty(u) && !u!.StartsWith("blob:")).Distinct().ToList();
                foreach (var src in sources)
                {
                    _headTitle.Text = L.T("جاري البحث عن الملف…");
                    _headSub.Text = Host(src!);
                    try { _media = await YtDlp.GetInfoAsync(src!, info, ct); break; }
                    catch (InvalidOperationException e) { Log.Write($"media {src}: {e.Message}"); lastError ??= e.Message; }
                    // On YouTube the page address is the right one; a stream address after it would only hide its error.
                    if (YtDlp.IsYoutube(src!)) break;
                }
                if (_media is not null && _media.Options.Count > 0) { if (await AsDirectFile(info, ct)) ShowFile(); else ShowMedia(); return; }
                if (_req.Url.StartsWith("http"))
                {
                    _probe = await Http.ProbeAsync(_req.Url, info, ct);
                    if (_probe.Error is null && !_probe.LooksLikeWebPage) { ShowFile(); return; }
                }
                ShowError(Suno.IsSuno(_req.PageUrl) ? L.T("لم يُعرف أي أغنية تعمل الآن. شغّل الأغنية في سونو ثم اضغط زر التحميل الذي يظهر فوق المشغّل، أو افتح صفحة الأغنية وانسخ رابطها.")
                    : lastError ?? L.T("لم يتم العثور على ملف يمكن تحميله في هذا الرابط."));
                return;
            }

            _probe = await Http.ProbeAsync(_req.Url, info, ct);
            if (_probe.Error is null && !_probe.LooksLikeWebPage) { ShowFile(); return; }

            // A page address (YouTube, Instagram…) pasted as a link: look for a video in it.
            _headTitle.Text = L.T("جاري البحث عن الملف…");
            string? mediaError = null;
            try
            {
                _media = await YtDlp.GetInfoAsync(_req.Url, info, ct);
                if (_media.Options.Count > 0) { if (await AsDirectFile(info, ct)) ShowFile(); else ShowMedia(); return; }
            }
            catch (InvalidOperationException e) { Log.Write($"media {_req.Url}: {e.Message}"); mediaError = e.Message; }

            if (YtDlp.IsYoutube(_req.Url)) ShowError(mediaError ?? L.T("لم يتم العثور على ملف يمكن تحميله في هذا الرابط."));
            else if (_probe.Error is null) ShowFile(); // a web page with no video: download the page itself
            else ShowError(mediaError ?? _probe.Error);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowError(e.Message); }
    }

    private void ShowError(string message)
    {
        _headTitle.Text = L.T("تعذر تحميل هذا الرابط");
        _headIcon.Data = Geometry.Parse(Look.Icons.Warning);
        _headIcon.Foreground = Look.Red;
        _body.Children.Clear();
        _body.Children.Add(Look.CardBox(Look.Text(message, 13, wrap: true)));
        var url = Look.Input(YtDlp.CleanUrl(_req.PageUrl ?? _req.Url), ltr: true);
        url.IsReadOnly = true;
        url.Margin = new Thickness(0, 10, 0, 0);
        _body.Children.Add(url);
        var retry = Look.Button(L.T("إعادة المحاولة"), Look.Icons.Refresh, click: async () => { Reset(); await LoadAsync(); });
        // Some sites refuse download programs: hand the link back to the browser, which downloads it itself.
        var inBrowser = Look.Button(L.T("التحميل بالمتصفح"), Look.Icons.Link, click: DownloadInBrowser);
        ToolTip.SetTip(inBrowser, L.T("يتحمل الملف بالمتصفح نفسه بدل IBDM Pro"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(retry);
        row.Children.Add(inBrowser);
        _body.Children.Add(row);
    }

    private void DownloadInBrowser()
    {
        LocalServer.LetBrowserDownload(_req.Url, _probe?.FinalUrl);
        Look.Open(_req.Url);
        Close();
    }

    private void Reset()
    {
        _headTitle.Text = L.T("جاري فحص الرابط…");
        _body.Children.Clear();
        _body.Children.Add(new ProgressBar { IsIndeterminate = true, Margin = new Thickness(0, 10), Foreground = Look.Accent });
        _body.Children.Add(Look.Ltr(_req.Url, 12, Look.Muted));
    }

    // ---------- a plain file ----------

    private void ShowFile()
    {
        var p = _probe!;
        if (Capture.IsTorrent(p))
        {
            var req = _req;
            if (string.IsNullOrWhiteSpace(req.FileName)) req.FileName = p.FileName;
            Dispatcher.UIThread.Post(() => { Close(); TorrentWindow.Open(req); });
            return;
        }
        var name = !string.IsNullOrWhiteSpace(_req.FileName) ? FileNames.Clean(Path.GetFileName(_req.FileName)) : p.FileName;
        var ext = Path.GetExtension(p.FileName);
        if (ext.Length > 0 && !name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && (Path.GetExtension(name).Length == 0 || _req.Kind == "audio")) name += ext;
        var size = p.Size > 0 ? p.Size : _req.Size;
        _category = _s.CategoryFor(name);
        SetHead(_category, L.T("معلومات الملف"), Host(p.FinalUrl));

        _body.Children.Clear();
        _body.Children.Add(Label(L.T("اسم الملف")));
        _name.Text = name;
        _body.Children.Add(_name);
        var facts = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,*,*") };
        void Fact(int col, string label, Control value)
        {
            var sp = new StackPanel { Spacing = 4 };
            sp.Children.Add(Look.Text(label, 11.5, Look.Muted));
            sp.Children.Add(value);
            Grid.SetColumn(sp, col);
            facts.Children.Add(sp);
        }
        _sizeValue.Text = Fmt.Size(size);
        Fact(0, L.T("الحجم"), _sizeValue);
        _typeValue.Text = TypeName(name, p.ContentType);
        Fact(1, L.T("النوع"), _typeValue);
        Fact(2, L.T("التحميل المجزأ"), Look.Text(p.Resumable ? L.F("مدعوم ✓ ({0} اتصالات)", _s.Connections) : L.T("غير مدعوم (اتصال واحد)"), 13, p.Resumable ? Look.Green : Look.Muted));
        var card = Look.CardBox(facts);
        card.Margin = new Thickness(0, 12, 0, 0);
        _body.Children.Add(card);
        AddWhere();
        _body.Children.Add(Label(L.T("الرابط")));
        string shown;
        try { shown = Uri.UnescapeDataString(p.FinalUrl); } catch (Exception) { shown = p.FinalUrl; }
        var url = Look.Input(shown, ltr: true);
        url.IsReadOnly = true;
        url.Foreground = Look.Muted;
        _body.Children.Add(url);
        _start.IsEnabled = _later.IsEnabled = true;
        _start.Focus();
        UpdateSpace();
    }

    // ---------- a video / audio page ----------

    /// <summary>A plain file that yt-dlp only "found" as an unknown stream: downloaded like any file when its
    /// address answers (true: show the file box); otherwise it stays with yt-dlp, as "the file as it is".</summary>
    private async Task<bool> AsDirectFile(RequestInfo info, CancellationToken ct)
    {
        var m = _media!;
        if (!string.Equals(m.Site, "Generic", StringComparison.OrdinalIgnoreCase)) return false;
        var video = m.Options.Where(o => !o.AudioOnly).ToList();
        if (video.Count == 0 || !video.All(o => o.Ext is "unknown_video" or "")) return false;
        var name = !string.IsNullOrWhiteSpace(_req.FileName) ? FileNames.Clean(Path.GetFileName(_req.FileName)) : FileNames.Clean(m.Title, "download");
        if (Path.GetExtension(name).Length == 0 && FileNames.ExtForMime(_req.Mime) is { } mimeExt) name += "." + mimeExt;
        foreach (var url in new[] { video[0].DirectUrl, _req.Url, m.Url }.Where(u => u is not null && u.StartsWith("http")).Distinct())
        {
            var probe = await Http.ProbeAsync(url!, info, ct);
            if (probe.Error is not null || probe.LooksLikeWebPage) continue;
            _probe = probe;
            if (Path.GetExtension(name).Length == 0 && Path.GetExtension(probe.FileName).Length > 0) name += Path.GetExtension(probe.FileName);
            _req.FileName = name;
            _media = null;
            return true;
        }
        _directFile = name;
        m.Title = name;
        m.Options.Clear();
        var ext = Path.GetExtension(name).TrimStart('.');
        m.Options.Add(new MediaOption
        {
            Label = L.T("الملف كما هو") + (ext.Length > 0 ? " — " + ext.ToUpperInvariant() : ""), FormatSpec = "best", Ext = ext,
            Size = _req.Size > 0 ? _req.Size : video[0].Size,
        });
        return false;
    }

    private void ShowMedia()
    {
        var m = _media!;
        _body.Children.Clear();
        if (_directFile is not null) SetHead(_s.CategoryFor(_directFile), L.T("معلومات الملف"), Host(m.Url));
        else SetHead(_s.CategoryNamed("فيديو") ?? _category, L.T("تحميل فيديو"), (m.Site is { Length: > 0 } site && site != "Generic" ? site + " — " : "") + Host(m.Url));
        var listUrl = new[] { _req.PageUrl, _req.Url }.FirstOrDefault(u => u is not null && YtDlp.IsPlaylistUrl(u));
        if (listUrl is not null && !_preview)
        {
            var whole = Look.Button(L.T("تحميل قائمة التشغيل كاملة…"), Look.Icons.List, click: () => { var u = listUrl; Close(); BatchWindow.ShowPlaylist(null, MacApp.Instance.Manager, u); });
            whole.Margin = new Thickness(0, 0, 0, 8);
            _body.Children.Add(whole);
        }
        var top = new DockPanel();
        if (!string.IsNullOrEmpty(m.Thumbnail))
        {
            var img = new Image { Width = 128, Height = 72, Stretch = Stretch.UniformToFill };
            var frame = new Border { Child = img, CornerRadius = new CornerRadius(7), ClipToBounds = true, Margin = new Thickness(0, 0, 10, 0), Background = Look.Card };
            DockPanel.SetDock(frame, Dock.Left);
            top.Children.Add(frame);
            var thumb = m.Thumbnail;
            _ = Task.Run(async () =>
            {
                try
                {
                    var bytes = await Http.Client.GetByteArrayAsync(thumb);
                    Dispatcher.UIThread.Post(() => img.Source = Bitmap.DecodeToWidth(new MemoryStream(bytes), 256));
                }
                catch (Exception) { }
            });
        }
        var titleBox = new StackPanel();
        titleBox.Children.Add(Look.Text(m.Title, 13, bold: true, wrap: true));
        if (m.Duration > 0) titleBox.Children.Add(Look.Text(L.T("المدة: ") + Fmt.Duration(m.Duration), 12, Look.Muted));
        top.Children.Add(titleBox);
        _body.Children.Add(top);

        _body.Children.Add(Label(L.T("الجودة")));
        var defaultOption = (_preferAudio ? m.Options.FirstOrDefault(o => o.AudioOnly) : null)
            ?? m.Options.FirstOrDefault(o => !o.AudioOnly && o.Height is > 0 and <= 1080 && o.Ext == "mp4")
            ?? m.Options.FirstOrDefault(o => !o.AudioOnly) ?? m.Options[0];
        // the qualities in one drop-down: video first, then audio only, each with its size
        var picker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 380, FlowDirection = FlowDirection.LeftToRight };
        foreach (var o in m.Options)
        {
            var row = new DockPanel { MinWidth = 480 };
            var size = Look.Ltr(o.SizeText, 13, o.Size > 0 ? Look.Gold : Look.Muted);
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            var g = Look.Icon(o.AudioOnly ? Look.Icons.Music : Look.Icons.Video, 15, Brush.Parse(o.AudioOnly ? "#A86BF0" : "#E5533D"));
            g.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(g, Dock.Left);
            row.Children.Add(g);
            row.Children.Add(Look.Text((o.AudioOnly ? L.T("صوت فقط") + " — " : "") + o.Label, 13));
            picker.Items.Add(new ComboBoxItem { Content = row, Tag = o });
        }
        picker.SelectionChanged += (_, _) => { if ((picker.SelectedItem as ComboBoxItem)?.Tag is MediaOption o) SelectOption(o); };
        _body.Children.Add(picker);
        picker.SelectedIndex = m.Options.IndexOf(defaultOption);
        _body.Children.Add(Label(L.T("اسم الملف")));
        _body.Children.Add(_name);
        AddWhere();
        _start.IsEnabled = _later.IsEnabled = true;
        _start.Focus();
    }

    private void SelectOption(MediaOption o)
    {
        _option = o;
        var stem = Path.GetFileNameWithoutExtension(_name.Text ?? "");
        if (string.IsNullOrWhiteSpace(stem) || _media is not null && string.IsNullOrEmpty(_name.Text)) stem = FileNames.Clean(_media?.Title, "video");
        _name.Text = _directFile ?? stem + "." + o.Ext;
        var cat = _directFile is not null ? _s.CategoryFor(_directFile) : o.AudioOnly ? _s.CategoryNamed("صوتيات") : _s.CategoryNamed("فيديو");
        if (cat is not null) SelectCategory(cat);
        UpdateSpace();
    }

    // ---------- where to save ----------

    private void AddWhere()
    {
        _body.Children.Add(Label(L.T("النوع (يحدد المجلد)")));
        _categories.Children.Clear();
        foreach (var c in _s.Categories)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            sp.Children.Add(Look.Icon(MainWindow.CategoryIcon(c), 13, Brush.Parse(c.Color)));
            sp.Children.Add(Look.Text(L.T(c.Name), 11.5));
            var chip = new ToggleButton { Content = sp, Tag = c, Padding = new Thickness(8, 4), Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(8) };
            chip.Click += (_, _) => SelectCategory((Category)chip.Tag!, fromChip: true);
            _categories.Children.Add(chip);
        }
        _body.Children.Add(_categories);
        _body.Children.Add(Label(L.T("قائمة الانتظار")));
        _queue.ItemsSource = _s.Queues.Select(q => q.Name).ToList();
        _queue.SelectedItem = _s.Queues.Any(q => q.Name == _req.QueueName) ? _req.QueueName : _s.Queues.FirstOrDefault()?.Name;
        var queueRow = new DockPanel();
        var newQueue = Look.Button(L.T("قائمة جديدة"), Look.Icons.Plus, click: async () =>
        {
            var name = await Dialogs.AskText(this, L.T("قائمة انتظار جديدة"), L.T("اسم القائمة"), "");
            if (string.IsNullOrWhiteSpace(name)) return;
            MacApp.Instance.Manager.CreateQueue(name.Trim());
            _queue.ItemsSource = _s.Queues.Select(q => q.Name).ToList();
            _queue.SelectedItem = _s.Queues.FirstOrDefault(q => q.Name == name.Trim())?.Name ?? _s.Queues.LastOrDefault()?.Name;
        });
        newQueue.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(newQueue, Dock.Right);
        queueRow.Children.Add(newQueue);
        queueRow.Children.Add(_queue);
        _body.Children.Add(queueRow);
        _body.Children.Add(Label(L.T("حفظ في")));
        var browse = Look.Button(L.T("تغيير…"), Look.Icons.Folder, click: async () =>
        {
            if (await Look.PickFolder(this, L.T("اختر مجلد الحفظ")) is { } d) { _folder.Text = d; _folderEdited = true; }
        });
        browse.Margin = new Thickness(8, 0, 0, 0);
        var row = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(_folder);
        _body.Children.Add(row);
        _body.Children.Add(_remember);
        var free = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 0, 0) };
        free.Children.Add(_freeLabel);
        free.Children.Add(_freeValue);
        _body.Children.Add(free);
        _body.Children.Add(_space);
        SelectCategory(_category);
    }

    private void SelectCategory(Category c, bool fromChip = false)
    {
        _category = c;
        foreach (var chip in _categories.Children.OfType<ToggleButton>()) chip.IsChecked = chip.Tag == c;
        if (!_folderEdited || fromChip)
        {
            _folder.Text = _s.FolderFor(c);
            _folderEdited = false;
        }
        SetHeadIcon(c);
    }

    private static TextBlock Label(string text)
    {
        var label = Look.Label(text);
        label.Margin = new Thickness(0, 8, 0, 3);
        return label;
    }

    private void UpdateSpace()
    {
        if (string.IsNullOrEmpty(_folder.Text)) return;
        try
        {
            var full = Path.GetFullPath(_folder.Text);
            var existing = full;
            while (!Directory.Exists(existing) && Path.GetDirectoryName(existing) is { } up) existing = up;
            var free = new DriveInfo(existing).AvailableFreeSpace;
            var need = _option?.Size ?? (_probe?.Size > 0 ? _probe.Size : _req.Size);
            var path = Path.Combine(_folder.Text, FileNames.Clean(_name.Text ?? ""));
            var exists = File.Exists(path) ? L.F("\nيوجد ملف بنفس الاسم — سيتم الحفظ باسم «{0}»", Path.GetFileName(FileNames.Unique(path))) : "";
            var low = need > 0 && free < need;
            _freeLabel.Text = low ? L.T("⚠ المساحة غير كافية — المتوفر:") : L.T("المساحة المتوفرة على القرص:");
            _freeValue.Text = Fmt.Size(free) + (low ? "  /  " + Fmt.Size(need).TrimStart('‎') : "");
            _freeLabel.Foreground = _freeValue.Foreground = low ? Look.Red : Look.Muted;
            _space.Text = exists.Trim();
            _space.IsVisible = exists.Length > 0;
        }
        catch (Exception) { _space.Text = ""; _freeLabel.Text = _freeValue.Text = ""; }
    }

    // ---------- start ----------

    private void Finish(bool startNow)
    {
        var name = FileNames.Clean((_name.Text ?? "").Trim());
        if (name.Length == 0) { _name.Focus(); return; }
        var folder = (_folder.Text ?? "").Trim();
        try
        {
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
        }
        catch (Exception e) { _ = Look.Message(this, L.T("المجلد غير صالح"), e.Message); return; }

        if (_remember.IsChecked == true)
        {
            _category.Folder = folder;
            _s.Save();
        }

        DownloadItem item;
        var queueName = _queue.SelectedItem as string ?? Settings.DefaultQueueName;
        if (_media is not null && _option is not null)
        {
            var o = _option;
            if (Path.GetExtension(name).TrimStart('.') != o.Ext) name = Path.GetFileNameWithoutExtension(name) + "." + o.Ext;
            var unique = Path.GetFileName(FileNames.Unique(Path.Combine(folder, name)));
            item = new DownloadItem
            {
                Kind = DownloadKind.Media, Url = _media.Url, PageUrl = _req.PageUrl ?? _media.Url, Request = _req.ToRequestInfo(),
                FileName = unique, Folder = folder, Category = _category.Name, QueueName = queueName, TotalBytes = o.Size,
                FormatSpec = o.FormatSpec, AudioOnly = o.AudioOnly, AudioFormat = o.AudioFormat, Quality = o.Label, ExactName = _directFile is not null,
            };
        }
        else if (_probe is not null)
        {
            item = new DownloadItem
            {
                Kind = DownloadKind.File, Url = _probe.FinalUrl, SourceUrl = _megaKey is null && _req.Url != _probe.FinalUrl && _req.Url.StartsWith("http") ? _req.Url : null, PageUrl = _megaLink ?? _req.PageUrl, Request = _megaKey is null ? _req.ToRequestInfo() : new RequestInfo(),
                FileName = name, Folder = folder, Category = _category.Name, QueueName = queueName,
                TotalBytes = _probe.Size, Resumable = _probe.Resumable, MegaKey = _megaKey,
            };
        }
        else return;

        MacApp.Instance.Manager.Add(item, startNow);
        Close();
    }

    // ---------- helpers ----------

    private void SetHead(Category c, string title, string sub)
    {
        _headTitle.Text = title;
        _headSub.Text = sub;
        SetHeadIcon(c);
    }

    private void SetHeadIcon(Category c)
    {
        _headIcon.Data = Geometry.Parse(MainWindow.CategoryIcon(c));
        _headIcon.Foreground = Brush.Parse(c.Color);
        var col = Color.Parse(c.Color);
        _headTile.Background = new SolidColorBrush(Color.FromArgb(0x30, col.R, col.G, col.B));
    }

    private static string Host(string url)
    {
        try { return new Uri(url).Host; } catch (Exception) { return url; }
    }

    private string TypeName(string name, string? mime)
    {
        var ext = FileNames.ExtOf(name).ToUpperInvariant();
        var cat = L.T(_s.CategoryFor(name).Name);
        return ext.Length > 0 ? $"{ext} — {cat}" : (mime ?? cat);
    }
}
