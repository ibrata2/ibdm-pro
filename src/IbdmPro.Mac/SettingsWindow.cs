using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace IbdmPro.Mac;

/// <summary>Every setting, in five sections (the same as on Windows).</summary>
public sealed class SettingsWindow : Window
{
    private readonly Settings _s;
    private readonly DownloadManager _manager;
    private readonly ContentControl _page = new();
    private readonly Dictionary<string, Control> _pages = [];
    private readonly Dictionary<string, Button> _navButtons = [];

    private readonly TextBox _root = Look.Input(ltr: true);
    private readonly CheckBox _startup, _tray, _notify, _showInfo, _resume, _updates, _showProgress, _showComplete, _capture;
    private readonly RadioButton _langAr = new(), _langEn = new();
    private readonly List<(RadioButton Button, string Key)> _themes = [];
    private readonly Slider _conn = new() { Minimum = 1, Maximum = 32, IsSnapToTickEnabled = true, TickFrequency = 1 };
    private readonly Slider _parallel = new() { Minimum = 1, Maximum = 10, IsSnapToTickEnabled = true, TickFrequency = 1 };
    private readonly TextBox _limit = Look.Input(ltr: true);
    private CheckBox _autoEngine = null!;
    private readonly TextBox _exts = Look.Input(ltr: true);
    private readonly TextBox _minSize = Look.Input(ltr: true);
    private readonly TextBox _excluded = Look.Input(ltr: true);
    private readonly TextBox _torrentPort = Look.Input(ltr: true);
    private readonly TextBox _torrentUpload = Look.Input(ltr: true);
    private CheckBox _torrentSeed = null!, _torrentOpen = null!, _unblock = null!, _freeProxy = null!;
    private readonly TextBox _proxy = Look.Input(ltr: true);
    private readonly StackPanel _catRows = new();
    private readonly List<(Category Cat, TextBox Name, TextBox Folder, TextBox Exts)> _catEdits = [];
    private readonly TextBlock _engineInfo = Look.Text("", 12, Look.Muted, wrap: true);

    public SettingsWindow(DownloadManager manager)
    {
        _manager = manager;
        _s = Settings.Load(); // a copy: Cancel throws it away
        Look.Setup(this, L.T("الإعدادات — IBDM Pro"), 860, 640);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 720;
        MinHeight = 480;

        _startup = Look.Check(L.T("تشغيل IBDM Pro مع بدء تشغيل الماك (مهم حتى يلتقط التحميلات دائماً)"), _s.StartWithWindows);
        _tray = Look.Check(L.T("عند إغلاق النافذة يبقى البرنامج يعمل بشريط القوائم بالأعلى"), _s.MinimizeToTray);
        _notify = Look.Check(L.T("إشعار عند اكتمال التحميل"), _s.NotifyOnComplete);
        _showProgress = Look.Check(L.T("إظهار نافذة تقدّم التحميل (التفاصيل والسرعة وكل اتصال) عند بدء كل تحميل"), _s.ShowProgressWindow);
        _showComplete = Look.Check(L.T("إظهار نافذة «اكتمل التحميل» بعد كل تحميل (فتح، فتح المجلد، سحب الملف لسطح المكتب)"), _s.ShowCompleteWindow);
        _showInfo = Look.Check(L.T("عرض نافذة «معلومات الملف» (الحجم والنوع ومكان الحفظ) قبل كل تحميل"), _s.ShowInfoBeforeDownload);
        _resume = Look.Check(L.T("استئناف التحميلات غير المكتملة تلقائياً عند تشغيل البرنامج"), _s.ResumeOnStart);
        _capture = Look.Check(L.T("التقاط التحميلات من المتصفح"), _s.CaptureEnabled);
        _updates = Look.Check(L.T("البحث عن تحديث تلقائياً عند تشغيل البرنامج"), _s.CheckUpdatesOnStart);

        _pages["general"] = General();
        _pages["speed"] = Speed();
        _pages["capture"] = CapturePage();
        _pages["types"] = Types();
        _pages["engine"] = Engine();

        var nav = new StackPanel { Margin = new Thickness(10, 14), Spacing = 2 };
        void NavItem(string key, string text, string icon)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(Look.Icon(icon, 15, Look.Gold));
            row.Children.Add(Look.Text(text, 13));
            var b = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(7) };
            b.Click += (_, _) => Show(key);
            _navButtons[key] = b;
            nav.Children.Add(b);
        }
        NavItem("general", L.T("عام"), Look.Icons.Cog);
        NavItem("speed", L.T("السرعة والاتصالات"), Look.Icons.Download);
        NavItem("capture", L.T("الالتقاط من المتصفح"), Look.Icons.Puzzle);
        NavItem("types", L.T("الأنواع والمجلدات"), Look.Icons.Folder);
        NavItem("engine", L.T("الإضافة ومحرك الفيديو"), Look.Icons.Video);

        var side = new Border { Width = 220, Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = nav };
        var save = Look.Button(L.T("حفظ"), Look.Icons.Check, true, Save);
        save.IsDefault = true;
        var cancel = Look.Button(L.T("إلغاء"), click: Close);
        cancel.IsCancel = true;
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(20, 10, 20, 14) };
        bottom.Children.Add(save);
        bottom.Children.Add(cancel);
        var main = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        main.Children.Add(bottom);
        _page.Margin = new Thickness(22, 16, 22, 4);
        main.Children.Add(new ScrollViewer { Content = _page });
        var root = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        root.Children.Add(main);
        Content = root;
        Show("general");
    }

    internal void Show(string key)
    {
        _page.Content = _pages[key];
        foreach (var (k, b) in _navButtons) b.Background = k == key ? Look.AccentSoft : Brushes.Transparent;
    }

    private static StackPanel Page(string title, string? sub = null)
    {
        var p = new StackPanel { Spacing = 4 };
        p.Children.Add(Look.Text(title, 18, bold: true));
        if (sub is not null) p.Children.Add(Look.Text(sub, 12, Look.Muted, wrap: true));
        return p;
    }

    private Control General()
    {
        var p = Page(L.T("عام"));
        p.Children.Add(Look.Label(L.T("المجلد الرئيسي للتحميلات (يُنشأ بداخله مجلد لكل نوع)")));
        _root.Text = _s.DownloadRoot;
        var browse = Look.Button(L.T("تغيير…"), Look.Icons.Folder, click: async () =>
        {
            if (await Look.PickFolder(this, L.T("اختر المجلد الرئيسي للتحميلات")) is { } d)
                _root.Text = Path.Combine(d, Path.GetFileName(d).Equals(Paths.FolderName, StringComparison.OrdinalIgnoreCase) ? "" : Paths.FolderName).TrimEnd('/');
        });
        browse.Margin = new Thickness(8, 0, 0, 0);
        var row = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(_root);
        p.Children.Add(row);
        p.Children.Add(new Border { Height = 10 });
        foreach (var c in new[] { _startup, _tray, _notify, _showInfo, _showProgress, _showComplete, _resume, _updates }) p.Children.Add(c);

        p.Children.Add(Look.Label("اللغة / Language"));
        var langs = new WrapPanel();
        void LangChoice(RadioButton rb, string text, string key)
        {
            rb.Content = Look.Text(text, 13);
            rb.GroupName = "lang";
            rb.Margin = new Thickness(0, 0, 16, 6);
            rb.IsChecked = (_s.Language == "en") == (key == "en");
            langs.Children.Add(rb);
        }
        LangChoice(_langAr, "العربية", "ar");
        LangChoice(_langEn, "English", "en");
        p.Children.Add(langs);

        p.Children.Add(Look.Label(L.T("المظهر")));
        var themes = new WrapPanel();
        void ThemeChoice(string text, string key)
        {
            var rb = new RadioButton { Content = Look.Text(text, 13), GroupName = "theme", Margin = new Thickness(0, 0, 16, 6), IsChecked = _s.Theme == key };
            _themes.Add((rb, key));
            themes.Children.Add(rb);
        }
        ThemeChoice(L.T("زجاجي أبيض وأحمر"), "glass");
        ThemeChoice(L.T("زجاجي أبيض"), "glass-white");
        ThemeChoice(L.T("زجاجي أحمر وأسود"), "glass-dark");
        ThemeChoice(L.T("زجاجي شفاف"), "glass-clear");
        ThemeChoice(L.T("متناسب مع ستايل الحاسبة"), "auto");
        ThemeChoice(L.T("كلاسيكي نهاري"), "light");
        ThemeChoice(L.T("كلاسيكي ليلي"), "dark");
        if (!_themes.Any(t => t.Button.IsChecked == true)) _themes[0].Button.IsChecked = true;
        p.Children.Add(themes);
        p.Children.Add(Look.Text(L.T("الستايلات الزجاجية تستخدم زجاج الماك الحقيقي: ما خلف النافذة يظهر بشكل ضبابي."), 12, Look.Muted, wrap: true));
        p.Children.Add(Look.Text(L.F("الوضع الحالي: {0}. تغيير المظهر يحتاج إعادة تشغيل البرنامج.", Look.ThemeName(Look.Mode)), 12, Look.Muted, wrap: true));
        var check = Look.Button(L.T("البحث عن أحدث إصدار"), Look.Icons.Refresh, click: () => Updater.ShowWindow(this));
        check.Margin = new Thickness(0, 14, 0, 0);
        p.Children.Add(check);
        return p;
    }

    private Control Speed()
    {
        var p = Page(L.T("السرعة والاتصالات"), L.T("كل ملف يتقسّم على عدة اتصالات تحمّل بنفس الوقت — هذا يسرّع التحميل كثيراً."));
        p.Children.Add(Look.Label(L.T("عدد الاتصالات لكل ملف")));
        p.Children.Add(SliderRow(_conn, _s.Connections, v => L.F("{0} اتصال", v)));
        p.Children.Add(Look.Label(L.T("عدد التحميلات بنفس الوقت")));
        p.Children.Add(SliderRow(_parallel, _s.MaxParallel, v => L.F("{0} تحميل", v)));
        p.Children.Add(Look.Label(L.T("حد أقصى للسرعة KB/ث (0 = بدون حد)")));
        _limit.Text = _s.SpeedLimitKBps.ToString();
        _limit.Width = 140;
        _limit.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(_limit);

        var head = Look.Text(L.T("التورنت"), 15, bold: true);
        head.Margin = new Thickness(0, 22, 0, 2);
        p.Children.Add(head);
        p.Children.Add(Look.Text(L.T("ملفات .torrent وروابط magnet تتحمّل من عدة أشخاص بنفس الوقت. الإضافة تلتقطها من المواقع وتفتحها بالبرنامج."), 12, Look.Muted, wrap: true));
        _torrentOpen = Look.Check(L.T("فتح روابط magnet وملفات .torrent بهذا البرنامج"), _s.TorrentOpenWithApp);
        p.Children.Add(_torrentOpen);
        _torrentSeed = Look.Check(L.T("مواصلة مشاركة التورنت بعد اكتمال التحميل (يساعد الآخرين)"), _s.TorrentSeedAfterDone);
        p.Children.Add(_torrentSeed);
        p.Children.Add(Look.Label(L.T("حد أقصى لسرعة الرفع KB/ث (0 = بدون حد)")));
        _torrentUpload.Text = _s.TorrentUploadKBps.ToString();
        _torrentUpload.Width = 140;
        _torrentUpload.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(_torrentUpload);
        p.Children.Add(Look.Label(L.T("منفذ التورنت (يتطبّق بعد إعادة تشغيل البرنامج)")));
        _torrentPort.Text = _s.TorrentPort.ToString();
        _torrentPort.Width = 140;
        _torrentPort.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(_torrentPort);

        var uh = Look.Text(L.T("المواقع المحظورة"), 15, bold: true);
        uh.Margin = new Thickness(0, 22, 0, 2);
        p.Children.Add(uh);
        p.Children.Add(Look.Text(L.T("إذا موقع محظور (مثل مواقع بحث التورنت) البرنامج يفتحه تلقائياً عبر DNS آمن، وإذا ما كفى عبر بروكسي — بس لهذا الموقع، والمواقع المفتوحة تبقى مباشرة بنفس سرعتها."), 12, Look.Muted, wrap: true));
        _unblock = Look.Check(L.T("فتح المواقع المحظورة تلقائياً"), _s.UnblockSites);
        p.Children.Add(_unblock);
        _freeProxy = Look.Check(L.T("البحث عن بروكسي مجاني شغال تلقائياً إذا احتاج"), _s.AutoFreeProxy);
        p.Children.Add(_freeProxy);
        p.Children.Add(Look.Label(L.T("بروكسي خاص بيك (اختياري) — مثل socks5://127.0.0.1:1080 أو http://host:port")));
        _proxy.Text = _s.ProxyAddress ?? "";
        p.Children.Add(_proxy);
        return p;
    }

    private static Control SliderRow(Slider s, int value, Func<int, string> label)
    {
        s.Value = value;
        var t = Look.Text(label(value), 13, Look.Gold, bold: true);
        t.Width = 100;
        s.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) t.Text = label((int)s.Value); };
        var row = new DockPanel();
        DockPanel.SetDock(t, Dock.Right);
        row.Children.Add(t);
        row.Children.Add(s);
        return row;
    }

    private Control CapturePage()
    {
        var p = Page(L.T("الالتقاط من المتصفح"), L.T("عندما تحمّل ملف من أي موقع، الإضافة توقف تحميل المتصفح وترسله لـ IBDM Pro."));
        p.Children.Add(_capture);
        p.Children.Add(Look.Label(L.T("أنواع الملفات التي يلتقطها البرنامج (امتدادات مفصولة بمسافة)")));
        _exts.Text = string.Join(" ", _s.CaptureExtensions);
        _exts.Height = 110;
        _exts.AcceptsReturn = true;
        _exts.TextWrapping = TextWrapping.Wrap;
        p.Children.Add(_exts);
        var reset = Look.Button(L.T("استعادة القائمة الافتراضية"), Look.Icons.Refresh, click: () => _exts.Text = string.Join(" ", Settings.DefaultCaptureExtensions()));
        reset.Margin = new Thickness(0, 6, 0, 0);
        p.Children.Add(reset);
        p.Children.Add(Look.Label(L.T("لا تلتقط الملفات الأصغر من (KB) — 0 = التقط الكل")));
        _minSize.Text = _s.MinCaptureSizeKB.ToString();
        _minSize.Width = 140;
        _minSize.HorizontalAlignment = HorizontalAlignment.Left;
        p.Children.Add(_minSize);
        p.Children.Add(Look.Label(L.T("مواقع يتركها البرنامج للمتصفح (موقع بكل سطر)")));
        _excluded.Text = string.Join(Environment.NewLine, _s.ExcludedSites);
        _excluded.Height = 90;
        _excluded.AcceptsReturn = true;
        p.Children.Add(_excluded);
        p.Children.Add(Look.Text(L.T("تلميح: إذا تريد المتصفح يحمّل ملف معيّن بنفسه، عطّل الالتقاط مؤقتاً من أيقونة الإضافة."), 12, Look.Muted, wrap: true));
        return p;
    }

    private Control Types()
    {
        var p = Page(L.T("الأنواع والمجلدات"), L.T("كل نوع ملفات يُحفظ بمجلد خاص داخل مجلد IBDM Pro. تقدر تغيّر اسم المجلد أو تختار مجلد بمكان ثاني."));
        p.Children.Add(_catRows);
        foreach (var c in _s.Categories) AddCatRow(c);
        var add = Look.Button(L.T("إضافة نوع جديد"), Look.Icons.Plus, click: () =>
        {
            var c = new Category { Name = L.T("نوع جديد"), Folder = L.T("نوع جديد"), Icon = "", Color = "#9AA0A6" };
            _s.Categories.Insert(Math.Max(0, _s.Categories.Count - 1), c);
            AddCatRow(c);
        });
        add.Margin = new Thickness(0, 8, 0, 0);
        p.Children.Add(add);
        return p;
    }

    private void AddCatRow(Category c)
    {
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("28,130,*,Auto"), RowDefinitions = RowDefinitions.Parse("Auto,Auto") };
        var icon = Look.Icon(MainWindow.CategoryIcon(c), 16, Brush.Parse(c.Color));
        Grid.SetRowSpan(icon, 2);
        grid.Children.Add(icon);
        var name = Look.Input(L.T(c.Name));
        name.Margin = new Thickness(6, 0, 6, 4);
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        var folder = Look.Input(c.Folder, ltr: true);
        folder.Margin = new Thickness(0, 0, 6, 4);
        ToolTip.SetTip(folder, L.T("اسم المجلد داخل مجلد IBDM Pro، أو مسار كامل"));
        Grid.SetColumn(folder, 2);
        grid.Children.Add(folder);
        var browse = Look.Button("…", click: async () => { if (await Look.PickFolder(this, L.T("مجلد ") + c.Name) is { } d) folder.Text = d; });
        browse.Margin = new Thickness(0, 0, 0, 4);
        Grid.SetColumn(browse, 3);
        grid.Children.Add(browse);
        var exts = Look.Input(string.Join(" ", c.Extensions), ltr: true);
        exts.FontSize = 12;
        exts.Margin = new Thickness(6, 0, 0, 0);
        if (c.Name == Settings.OtherCategory) { exts.IsEnabled = false; exts.Text = L.T("(أي ملف آخر)"); name.IsEnabled = false; }
        Grid.SetRow(exts, 1);
        Grid.SetColumn(exts, 1);
        Grid.SetColumnSpan(exts, 3);
        grid.Children.Add(exts);
        var card = Look.CardBox(grid, 10);
        card.Margin = new Thickness(0, 10, 0, 0);
        _catRows.Children.Add(card);
        _catEdits.Add((c, name, folder, exts));
    }

    private Control Engine()
    {
        var p = Page(L.T("الإضافة ومحرك الفيديو"));
        var server = MacApp.Instance.Server;
        var connected = server is not null && (DateTime.Now - server.LastExtensionContact).TotalMinutes < 3;
        p.Children.Add(Look.Label(L.T("إضافة المتصفح")));
        p.Children.Add(Look.Text(server is null ? L.T("⚠ خادم الإضافة متوقف (المنفذ مستخدم)") : connected ? L.T("✓ الإضافة متصلة بالبرنامج") : L.T("الإضافة لم تتصل بعد — ثبّتها من الزر بالأسفل"),
            13, server is null ? Look.Red : connected ? Look.Green : Look.Muted));
        var guide = Look.Button(L.T("طريقة تثبيت الإضافة"), Look.Icons.Puzzle, true, () => ExtensionGuide.Show(this));
        guide.Margin = new Thickness(0, 8, 0, 0);
        p.Children.Add(guide);
        p.Children.Add(Look.Label(L.T("محرك تحميل الفيديو (yt-dlp)")));
        p.Children.Add(Look.Text(L.T("مواقع الفيديو تغيّر طريقة عملها باستمرار. إذا فشل تحميل فيديو من موقع كان يشتغل، حدّث المحرك من هنا."), 12, Look.Muted, wrap: true));
        _autoEngine = Look.Check(L.T("تحديث محرك الفيديو تلقائياً (كل يوم، وفوراً إذا فشل تحميل فيديو)"), _s.AutoUpdateEngine);
        p.Children.Add(_autoEngine);
        if (YtDlp.LastUpdateCheck != DateTime.MinValue)
            p.Children.Add(Look.Text(L.F("آخر فحص لتحديث المحرك: {0}", YtDlp.LastUpdateCheck.ToLocalTime().ToString("yyyy/MM/dd HH:mm")), 11.5, Look.Muted));
        Button update = null!;
        update = Look.Button(L.T("تحديث محرك الفيديو"), Look.Icons.Refresh, click: async () =>
        {
            update.IsEnabled = false;
            _engineInfo.Text = L.T("جاري التحديث…");
            try { _engineInfo.Text = await YtDlp.UpdateAsync(); }
            catch (Exception e) { _engineInfo.Text = L.T("تعذر التحديث: ") + e.Message; }
            update.IsEnabled = true;
        });
        update.Margin = new Thickness(0, 8, 0, 6);
        p.Children.Add(update);
        _engineInfo.FlowDirection = FlowDirection.LeftToRight;
        p.Children.Add(_engineInfo);
        p.Children.Add(Look.Label(L.T("ملفات البرنامج")));
        p.Children.Add(Look.Button(L.T("فتح مجلد بيانات البرنامج"), Look.Icons.Folder, click: () => Look.Open(Paths.AppData)));
        return p;
    }

    private async void Save()
    {
        _s.DownloadRoot = (_root.Text ?? "").Trim().Length > 0 ? _root.Text!.Trim() : new Settings().DownloadRoot;
        _s.StartWithWindows = _startup.IsChecked == true;
        _s.MinimizeToTray = _tray.IsChecked == true;
        _s.NotifyOnComplete = _notify.IsChecked == true;
        _s.ShowInfoBeforeDownload = _showInfo.IsChecked == true;
        _s.ShowProgressWindow = _showProgress.IsChecked == true;
        _s.ShowCompleteWindow = _showComplete.IsChecked == true;
        _s.ResumeOnStart = _resume.IsChecked == true;
        _s.CheckUpdatesOnStart = _updates.IsChecked == true;
        _s.AutoUpdateEngine = _autoEngine.IsChecked == true;
        YtDlp.AutoUpdateOnFailure = _s.AutoUpdateEngine;
        var oldTheme = Settings.Current.Theme;
        var oldLang = Settings.Current.Language;
        _s.Language = _langEn.IsChecked == true ? "en" : "ar";
        _s.Theme = _themes.FirstOrDefault(t => t.Button.IsChecked == true).Key ?? "glass";
        _s.Connections = (int)_conn.Value;
        _s.MaxParallel = (int)_parallel.Value;
        _s.SpeedLimitKBps = int.TryParse(_limit.Text?.Trim(), out var lim) && lim > 0 ? lim : 0;
        _s.TorrentOpenWithApp = _torrentOpen.IsChecked == true;
        _s.UnblockSites = _unblock.IsChecked == true;
        _s.AutoFreeProxy = _freeProxy.IsChecked == true;
        _s.ProxyAddress = (_proxy.Text ?? "").Trim() is { Length: > 0 } px ? px : null;
        _s.TorrentSeedAfterDone = _torrentSeed.IsChecked == true;
        _s.TorrentUploadKBps = int.TryParse(_torrentUpload.Text?.Trim(), out var up) && up > 0 ? up : 0;
        _s.TorrentPort = int.TryParse(_torrentPort.Text?.Trim(), out var port) && port is > 1024 and < 65536 ? port : 51413;
        _s.CaptureEnabled = _capture.IsChecked == true;
        _s.CaptureExtensions = Words(_exts.Text ?? "");
        _s.MinCaptureSizeKB = int.TryParse(_minSize.Text?.Trim(), out var min) && min > 0 ? min : 0;
        _s.ExcludedSites = (_excluded.Text ?? "").Split(['\n', '\r', ' ', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim().Replace("https://", "").Replace("http://", "").TrimEnd('/')).Where(x => x.Length > 0).Distinct().ToList();
        foreach (var (cat, name, folder, exts) in _catEdits)
        {
            if (cat.Name != Settings.OtherCategory)
            {
                var n = (name.Text ?? "").Trim();
                if (n == L.T(cat.Name)) n = cat.Name;
                if (n.Length > 0 && n != cat.Name && _s.Categories.All(c => c == cat || c.Name != n))
                {
                    foreach (var i in _manager.Items.Where(i => i.Category == cat.Name)) i.Category = n;
                    cat.Name = n;
                }
                cat.Extensions = Words(exts.Text ?? "");
            }
            cat.Folder = (folder.Text ?? "").Trim().Length > 0 ? folder.Text!.Trim() : cat.Name;
        }
        _s.Save();
        MacIntegration.ApplyAutoStart(_s.StartWithWindows);
        MacIntegration.ApplyTorrentHandler(_s.TorrentOpenWithApp);
        _manager.Limiter.BytesPerSecond = _s.SpeedLimitKBps * 1024L;
        _manager.Save();
        var owner = Owner as Window;
        Close();
        if (owner is null) return;
        if (_s.Language != oldLang)
        {
            var en = _s.Language == "en";
            if (await Look.Ask(owner, en ? "Language" : "اللغة",
                    en ? "Restart IBDM Pro now to switch to English? (Downloads continue after restarting)" : "إعادة تشغيل IBDM Pro الآن للتحويل إلى العربية؟ (التحميلات تكمل بعد التشغيل)",
                    en ? "Restart now" : "إعادة التشغيل الآن", en ? "Later" : "لاحقاً") == 0)
                MacApp.Instance.Restart();
            return;
        }
        if (_s.Theme != oldTheme && await Look.Ask(owner, L.T("تغيير المظهر"), L.T("إعادة تشغيل IBDM Pro الآن لتطبيق الألوان الجديدة؟ (التحميلات تكمل بعد التشغيل)"), L.T("إعادة التشغيل الآن"), L.T("لاحقاً")) == 0)
            MacApp.Instance.Restart();
    }

    private static List<string> Words(string text) =>
        text.Split([' ', ',', '\n', '\r', '\t', '؛', '،'], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim().TrimStart('.').ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToList();
}
