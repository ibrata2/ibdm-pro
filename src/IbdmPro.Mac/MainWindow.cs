using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace IbdmPro.Mac;

/// <summary>One row of the download list.</summary>
public sealed class Row(DownloadItem item) : INotifyPropertyChanged
{
    public DownloadItem Item { get; } = item;
    public event PropertyChangedEventHandler? PropertyChanged;

    private Category Cat => Settings.Current.CategoryNamed(Item.Category) ?? Settings.Current.CategoryFor(Item.FileName);
    public string Name => Item.FileName;
    public Geometry Glyph => Geometry.Parse(Item.Kind == DownloadKind.Torrent ? Look.Icons.Magnet : MainWindow.CategoryIcon(Cat));
    public IBrush GlyphBrush => Item.Kind == DownloadKind.Torrent ? Look.Green : Brush.Parse(Cat.Color);
    public string Size => Item.TotalBytes > 0 ? Fmt.Size(Item.TotalBytes) : (Item.Downloaded > 0 ? Fmt.Size(Item.Downloaded) : "—");
    public double Percent => Item.Percent;
    public string Speed => Item.Status == DownloadStatus.Downloading ? Fmt.Speed(Item.Speed) : "";
    public string Eta => Item.Status == DownloadStatus.Downloading && Item.TotalBytes > 0 ? Fmt.Eta(Item.TotalBytes - Item.Downloaded, Item.Speed) : "";
    public string Status => Item.Status == DownloadStatus.Error ? L.T("خطأ — ") + Item.Error
        : Item.Status == DownloadStatus.Completed ? Item.StatusText
        : Item.TotalBytes > 0 && Item.Downloaded > 0 ? $"{Item.Percent:0.#}%  {Item.StatusText}" : Item.StatusText;
    public bool BarVisible => Item.Status is not (DownloadStatus.Completed or DownloadStatus.Error) && Item.TotalBytes > 0 && Item.Downloaded > 0;
    public string Category => Item.Kind == DownloadKind.Torrent ? L.T("تورنت") : L.T(Item.Category);
    public string Description => Item.Description ?? Item.Quality ?? "";
    public IBrush StatusBrush => Item.Status switch
    {
        DownloadStatus.Completed => Look.Green,
        DownloadStatus.Error => Look.Red,
        DownloadStatus.Downloading or DownloadStatus.Processing => Look.Gold,
        _ => Look.Muted,
    };
    public IBrush BarBrush => Item.Status == DownloadStatus.Paused ? Look.Muted : Look.Accent;
    public string Date => (Item.Finished ?? Item.Added).ToString("yyyy/MM/dd HH:mm");
    public bool PauseVisible => Item.IsActive || Item.Status == DownloadStatus.Queued;
    public bool ResumeVisible => Item.Status is DownloadStatus.Paused or DownloadStatus.Error;
    public bool FolderVisible => Item.Status == DownloadStatus.Completed;

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

public sealed class MainWindow : Window
{
    private readonly DownloadManager _manager;
    private readonly ObservableCollection<Row> _rows = [];
    private readonly Dictionary<string, Row> _byId = [];
    private readonly ListBox _list = new();
    private readonly TextBox _search = Look.Input();
    private readonly StackPanel _nav = new() { Margin = new Thickness(10, 12), Spacing = 2 };
    private readonly Dictionary<string, TextBlock> _counts = [];
    private readonly Dictionary<string, Button> _navButtons = [];
    private readonly TextBlock _empty = Look.Text(L.T("لا توجد تحميلات هنا بعد.\nاضغط «إضافة رابط» أو حمّل أي ملف من المتصفح وسيلتقطه IBDM Pro."), 14, Look.Muted, wrap: true);
    private readonly TextBlock _extStatus = Look.Text("", 12, Look.Muted);
    private readonly Avalonia.Controls.Shapes.Rectangle _extDot = Look.Dot(Look.Muted);
    private readonly TextBlock _speed = Look.Text("", 12, Look.Gold);
    private readonly TextBlock _detail = Look.Text("", 12, Look.Muted);
    private readonly Border _updateBanner = new() { IsVisible = false };
    private readonly ContentControl _adHost = new();
    private string _filter = "all";
    private string _sortBy = "date";
    private bool _sortDesc = true;

    /// <summary>Column widths of the list (header and rows share them).</summary>
    private const string Columns = "3*,80,90,200,95,90,104,128,2*";

    /// <summary>The category icons (the Windows version uses Segoe glyphs; here the same shapes as paths).</summary>
    public static string CategoryIcon(Category c) => c.Folder.ToLowerInvariant() switch
    {
        "video" => Look.Icons.Video,
        "audio" => Look.Icons.Music,
        "compressed" => "M14,17H12V15H10V13H12V15H14M14,9H12V11H14V13H12V11H10V9H12V7H10V5H12V7H14M19,3H5C3.89,3 3,3.89 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19V5C21,3.89 20.1,3 19,3Z",
        "programs" => "M21,16H3V4H21M21,2H3C1.89,2 1,2.89 1,4V16A2,2 0 0,0 3,18H10V20H8V22H16V20H14V18H21A2,2 0 0,0 23,16V4C23,2.89 22.1,2 21,2Z",
        "documents" => "M14,17H7V15H14M17,13H7V11H17M17,9H7V7H17M19,3H5C3.89,3 3,3.89 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19V5C21,3.89 20.1,3 19,3Z",
        "images" => "M8.5,13.5L11,16.5L14.5,12L19,18H5M21,19V5C21,3.89 20.1,3 19,3H5A2,2 0 0,0 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19Z",
        "torrent" => Look.Icons.Magnet,
        _ => Look.Icons.File,
    };

    public MainWindow(DownloadManager manager)
    {
        _manager = manager;
        Look.Setup(this, $"{MacApp.ProductName} {MacApp.Version}", 1280, 740);
        MinWidth = 900;
        MinHeight = 500;

        var root = new DockPanel();
        var top = Toolbar();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        DockPanel.SetDock(_updateBanner, Dock.Top);
        root.Children.Add(_updateBanner);
        var status = StatusBar();
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        var detailBar = new Border { Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 6), Child = _detail };
        DockPanel.SetDock(detailBar, Dock.Bottom);
        root.Children.Add(detailBar);

        var side = new DockPanel();
        _adHost.Margin = new Thickness(10, 6, 10, 10);
        DockPanel.SetDock(_adHost, Dock.Bottom);
        side.Children.Add(_adHost);
        side.Children.Add(new ScrollViewer { Content = _nav });
        var sidebar = new Border { Width = 196, Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = side };
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);
        BuildNav();

        var center = new Grid();
        center.Children.Add(BuildList());
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.TextAlignment = TextAlignment.Center;
        _empty.IsHitTestVisible = false;
        center.Children.Add(_empty);
        root.Children.Add(center);
        Content = root;

        _manager.ListChanged += () => Dispatcher.UIThread.Post(Sync);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Sync();
        timer.Start();
        Sync();

        Closing += OnClosing;
        KeyDown += OnKey;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (FileDrag.Busy) return; // our own file being dragged out
            foreach (var f in e.Data.GetFiles() ?? [])
                if (f.TryGetLocalPath() is { } p && Torrents.IsTorrentFile(p)) TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = p });
        });
        Settings.Changed += () => Dispatcher.UIThread.Post(() => { BuildNav(); Sync(); });
    }

    /// <summary>Marks a newer version (found in the background) with a banner.</summary>
    public void ShowUpdateBadge(string version)
    {
        var row = new DockPanel { Margin = new Thickness(14, 8) };
        var close = Look.Button("", Look.Icons.Close, click: () => _updateBanner.IsVisible = false);
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        var go = Look.Button(L.T("تحديث الآن"), Look.Icons.Download, true, () => Updater.ShowWindow(this));
        go.Margin = new Thickness(8, 0);
        DockPanel.SetDock(go, Dock.Right);
        row.Children.Add(go);
        row.Children.Add(Look.Text(L.F("يتوفر إصدار جديد من IBDM Pro: {0}", version), 13, Look.Ink, bold: true));
        _updateBanner.Child = row;
        _updateBanner.Background = Brush.Parse("#33F0B54A");
        _updateBanner.BorderBrush = Look.Gold;
        _updateBanner.BorderThickness = new Thickness(0, 0, 0, 1);
        _updateBanner.IsVisible = true;
    }

    // ---------------------------------------------------------------- layout

    private Control Toolbar()
    {
        MenuItem Command(string title, Action action)
        {
            var item = new MenuItem { Header = L.T(title) };
            item.Click += (_, _) => action();
            return item;
        }
        var menus = new Menu { Background = Look.Panel };
        var tasks = new MenuItem { Header = L.T("المهام") };
        tasks.Items.Add(Command("تحميل جديد", AddUrl));
        tasks.Items.Add(Command("تحميل فيديو من رابط…", AddVideo));
        tasks.Items.Add(Command("روابط متعددة…", () => BatchWindow.ShowLinks(this, _manager)));
        tasks.Items.Add(Command("ألبوم Pinterest…", () => PinterestWindow.Show(this, _manager)));
        tasks.Items.Add(Command("إضافة تورنت…", () => TorrentWindow.Open()));
        tasks.Items.Add(Command("بحث التورنت…", () => TorrentSearchWindow.Open()));
        tasks.Items.Add(Command("قائمة انتظار جديدة…", NewQueue));
        tasks.Items.Add(new Separator());
        tasks.Items.Add(Command("خروج", () => MacApp.Instance.Quit()));
        var file = new MenuItem { Header = L.T("ملف") };
        file.Items.Add(Command("فتح المجلد", OpenSelectedFolder));
        file.Items.Add(Command("الإعدادات", OpenSettings));
        var downloads = new MenuItem { Header = L.T("التحميل") };
        downloads.Items.Add(Command("استئناف", () => ForSelected(i => _manager.Resume(i))));
        downloads.Items.Add(Command("إيقاف", () => ForSelected(i => _manager.Pause(i))));
        downloads.Items.Add(Command("إيقاف الكل", _manager.PauseAll));
        downloads.Items.Add(new Separator());
        downloads.Items.Add(Command("حذف", Delete));
        downloads.Items.Add(Command("حذف المكتملة", DeleteCompleted));
        downloads.Items.Add(QueueTargets(L.T("نقل إلى قائمة")));
        var queues = new MenuItem { Header = L.T("قوائم الانتظار") };
        queues.Items.Add(new MenuItem());
        queues.SubmenuOpened += (_, _) => FillQueueItems(queues);
        var view = new MenuItem { Header = L.T("عرض") };
        view.Items.Add(Command("كل التحميلات", () => SetFilter("all")));
        view.Items.Add(Command("قيد التحميل", () => SetFilter("active")));
        view.Items.Add(Command("غير مكتملة", () => SetFilter("unfinished")));
        view.Items.Add(Command("مكتملة", () => SetFilter("done")));
        view.Items.Add(Command("التورنت", () => SetFilter("torrent")));
        view.Items.Add(new Separator());
        foreach (var c in Settings.Current.Categories) view.Items.Add(Command(c.Name, () => SetFilter("cat:" + c.Name)));
        foreach (var q in Settings.Current.Queues) view.Items.Add(Command(q.Name, () => SetFilter("queue:" + q.Name)));
        var help = new MenuItem { Header = L.T("تعليمات") };
        help.Items.Add(Command("الرسائل", () => MessagesWindow.Show(this)));
        help.Items.Add(Command("الإضافة", () => ExtensionGuide.Show(this)));
        help.Items.Add(Command("التحديثات", () => Updater.ShowWindow(this)));
        help.Items.Add(Command("حول", () => AboutWindow.Show(this)));
        var registration = new MenuItem { Header = L.T("التسجيل") };
        registration.Items.Add(new MenuItem { Header = L.T("البرنامج مجاني وكامل"), IsEnabled = false });
        registration.Items.Add(new Separator());
        registration.Items.Add(Command("موقع البرامج", () => Look.Open(Updater.Page)));
        registration.Items.Add(Command("للمزيد من البرامج على تيليغرام", () => Look.Open("https://t.me/ibraprogram")));
        registration.Items.Add(Command("تيك توك", () => Look.Open("https://www.tiktok.com/@ibraprogram")));
        foreach (var m in new[] { tasks, file, downloads, queues, view, help, registration }) menus.Items.Add(m);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 4) };
        buttons.Children.Add(Look.Tool(L.T("إضافة رابط"), Look.Icons.Plus, AddUrl, Look.Accent));
        buttons.Children.Add(Look.Tool(L.T("تحميل فيديو"), Look.Icons.Video, AddVideo, Look.Red));
        buttons.Children.Add(Look.Tool(L.T("روابط متعددة"), Look.Icons.List, () => BatchWindow.ShowLinks(this, _manager)));
        buttons.Children.Add(Look.Tool(L.T("ألبوم Pinterest"), "M12,2A10,10 0 0,0 2,12C2,16.25 4.67,19.9 8.44,21.34C8.35,20.56 8.26,19.27 8.44,18.38L9.73,12.86C9.73,12.86 9.39,12.17 9.39,11.17C9.39,9.5 10.39,8.29 11.5,8.29C12.5,8.29 13,9.04 13,9.93C13,10.94 12.35,12.43 12,13.82C11.73,15 12.6,15.97 13.77,15.97C15.89,15.97 17.5,13.74 17.5,10.5C17.5,7.64 15.44,5.64 12.5,5.64C9.08,5.64 7.07,8.2 7.07,10.85C7.07,11.89 7.47,13 7.97,13.59C8.07,13.71 8.08,13.81 8.05,13.93C7.96,14.31 7.75,15.13 7.71,15.29C7.66,15.5 7.54,15.55 7.32,15.44C5.83,14.73 4.9,12.54 4.9,10.79C4.9,7 7.64,3.53 12.85,3.53C17.03,3.53 20.28,6.5 20.28,10.48C20.28,14.63 17.65,17.97 14,17.97C12.79,17.97 11.63,17.34 11.24,16.6L10.49,19.45C10.22,20.5 9.5,21.82 9,22.63C10.13,23 11.31,23.17 12.5,23.17A10,10 0 0,0 22.5,13.17A10,10 0 0,0 12.5,3.17", () => PinterestWindow.Show(this, _manager), Look.Red));
        buttons.Children.Add(Look.Tool(L.T("تورنت"), Look.Icons.Magnet, () => TorrentWindow.Open(), Look.Green));
        buttons.Children.Add(Look.Tool(L.T("استئناف"), Look.Icons.Play, () => ForSelected(i => _manager.Resume(i)), Look.Green));
        buttons.Children.Add(Look.Tool(L.T("إيقاف"), Look.Icons.Pause, () => ForSelected(i => _manager.Pause(i))));
        buttons.Children.Add(Look.Tool(L.T("إيقاف الكل"), Look.Icons.Pause, _manager.PauseAll));
        buttons.Children.Add(Look.Tool(L.T("حذف"), Look.Icons.Delete, Delete, Look.Red));
        buttons.Children.Add(Look.Tool(L.T("حذف المكتملة"), Look.Icons.Check, DeleteCompleted, Look.Red));
        buttons.Children.Add(new Border { Width = 1, Height = 44, Background = Look.Line, Margin = new Thickness(6, 0) });
        buttons.Children.Add(Look.Tool(L.T("البحث عن تحديث"), Look.Icons.Refresh, () => Updater.ShowWindow(this), Look.Green));
        buttons.Children.Add(Look.Tool(L.T("خيارات"), Look.Icons.Cog, OpenSettings));
        var queueButton = Look.Tool(L.T("قوائم الانتظار"), Look.Icons.Clock, () => { });
        var queueMenu = new ContextMenu();
        queueButton.ContextMenu = queueMenu;
        queueButton.Click += (_, _) => { FillQueueMenu(queueMenu); queueMenu.Open(queueButton); };
        buttons.Children.Add(queueButton);

        _search.Width = 200;
        _search.Watermark = L.T("بحث");
        _search.VerticalAlignment = VerticalAlignment.Center;
        _search.Margin = new Thickness(10, 0, 14, 0);
        _search.TextChanged += (_, _) => Sync();
        var tools = new DockPanel { Background = Look.Panel, LastChildFill = false };
        DockPanel.SetDock(_search, Dock.Right);
        tools.Children.Add(_search);
        var scroller = new ScrollViewer { Content = buttons, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        DockPanel.SetDock(scroller, Dock.Left);
        tools.Children.Add(scroller);

        var layout = new StackPanel { Background = Look.Panel };
        layout.Children.Add(menus);
        layout.Children.Add(new Border { Height = 1, Background = Look.Line });
        layout.Children.Add(tools);
        return new Border { Child = layout, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    private MenuItem QueueTargets(string title)
    {
        var parent = new MenuItem { Header = title };
        parent.Items.Add(new MenuItem());
        parent.SubmenuOpened += (_, _) =>
        {
            parent.Items.Clear();
            foreach (var q in Settings.Current.Queues)
            {
                var target = new MenuItem { Header = q.Name };
                target.Click += (_, _) => { _manager.MoveToQueue(Selected(), q.Name); Sync(); };
                parent.Items.Add(target);
            }
            parent.Items.Add(new Separator());
            var create = new MenuItem { Header = L.T("قائمة انتظار جديدة…") };
            create.Click += async (_, _) =>
            {
                var sel = Selected();
                var name = await CreateQueue();
                if (name is not null && sel.Count > 0) { _manager.MoveToQueue(sel, name); Sync(); }
            };
            parent.Items.Add(create);
        };
        return parent;
    }

    private void FillQueueItems(MenuItem parent)
    {
        parent.Items.Clear();
        foreach (var i in QueueMenuItems()) parent.Items.Add(i);
    }

    private void FillQueueMenu(ContextMenu menu)
    {
        menu.Items.Clear();
        foreach (var i in QueueMenuItems()) menu.Items.Add(i);
    }

    private List<Control> QueueMenuItems()
    {
        var items = new List<Control>();
        var startAll = new MenuItem { Header = L.T("بدء كل القوائم") };
        startAll.Click += (_, _) => { foreach (var q in Settings.Current.Queues) _manager.SetQueueRunning(q.Name, true); };
        items.Add(startAll);
        var stopAll = new MenuItem { Header = L.T("إيقاف كل القوائم") };
        stopAll.Click += (_, _) => { foreach (var q in Settings.Current.Queues) _manager.SetQueueRunning(q.Name, false); };
        items.Add(stopAll);
        items.Add(new Separator());
        foreach (var q in Settings.Current.Queues) items.Add(QueueItem(q.Name));
        items.Add(new Separator());
        items.Add(QueueTargets(L.T("إضافة المحدد إلى قائمة الانتظار")));
        var create = new MenuItem { Header = L.T("قائمة انتظار جديدة…") };
        create.Click += (_, _) => NewQueue();
        items.Add(create);
        return items;
    }

    private MenuItem QueueItem(string name)
    {
        var parent = new MenuItem { Header = name };
        var start = new MenuItem { Header = L.T("بدء القائمة") };
        start.Click += (_, _) => _manager.SetQueueRunning(name, true);
        var stop = new MenuItem { Header = L.T("إيقاف القائمة") };
        stop.Click += (_, _) => _manager.SetQueueRunning(name, false);
        var schedule = new MenuItem { Header = L.T("جدولة…") };
        schedule.Click += (_, _) => ScheduleWindow.Show(this, name);
        parent.Items.Add(start);
        parent.Items.Add(stop);
        parent.Items.Add(schedule);
        return parent;
    }

    internal void SetFilter(string filter)
    {
        _filter = filter;
        foreach (var (k, b) in _navButtons) b.Background = k == filter ? Look.AccentSoft : Brushes.Transparent;
        Sync();
    }

    private Control StatusBar()
    {
        var bar = new DockPanel { Background = Look.Panel, LastChildFill = false };
        var credit = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 5), Spacing = 4 };
        credit.Children.Add(Look.Text(L.T("برمجة و تطوير "), 12, Look.Muted));
        credit.Children.Add(Look.Text(L.T("ابراهيم الخزرجي"), 12, Look.Gold, bold: true));
        DockPanel.SetDock(credit, Dock.Left);
        bar.Children.Add(credit);
        var ext = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 5), Spacing = 6, Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent };
        ext.Children.Add(_extDot);
        ext.Children.Add(_extStatus);
        ext.PointerReleased += (_, _) => ExtensionGuide.Show(this);
        DockPanel.SetDock(ext, Dock.Right);
        bar.Children.Add(ext);
        _speed.Margin = new Thickness(14, 5);
        DockPanel.SetDock(_speed, Dock.Right);
        bar.Children.Add(_speed);
        return new Border { Child = bar, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
    }

    private void BuildNav()
    {
        _nav.Children.Clear();
        _counts.Clear();
        _navButtons.Clear();
        _nav.Children.Add(NavItem("all", L.T("كل التحميلات"), Look.Icons.Download, Look.Accent));
        _nav.Children.Add(NavItem("active", L.T("قيد التحميل"), Look.Icons.Play, Look.Gold));
        _nav.Children.Add(NavItem("unfinished", L.T("غير مكتملة"), Look.Icons.Pause, Look.Muted));
        _nav.Children.Add(NavItem("done", L.T("مكتملة"), Look.Icons.Check, Look.Green));
        _nav.Children.Add(NavItem("torrent", L.T("التورنت"), Look.Icons.Magnet, Look.Green));
        var search = Look.Button(L.T("بحث التورنت"), Look.Icons.Search, click: () => TorrentSearchWindow.Open());
        search.Background = Brushes.Transparent;
        search.BorderThickness = new Thickness(0);
        search.Margin = new Thickness(14, 0, 0, 2);
        search.HorizontalAlignment = HorizontalAlignment.Stretch;
        search.HorizontalContentAlignment = HorizontalAlignment.Left;
        _nav.Children.Add(search);
        var h = Look.Text(L.T("الفئات"), 11.5, Look.Muted);
        h.Margin = new Thickness(10, 14, 0, 6);
        _nav.Children.Add(h);
        foreach (var c in Settings.Current.Categories) _nav.Children.Add(NavItem("cat:" + c.Name, L.T(c.Name), CategoryIcon(c), Brush.Parse(c.Color)));
        var qh = Look.Text(L.T("قوائم الانتظار"), 11.5, Look.Muted);
        qh.Margin = new Thickness(10, 14, 0, 6);
        _nav.Children.Add(qh);
        foreach (var q in Settings.Current.Queues)
        {
            var row = NavItem("queue:" + q.Name, q.Name, q.IsRunning ? Look.Icons.Play : Look.Icons.Clock, q.IsRunning ? Look.Green : Look.Muted);
            var menu = new ContextMenu();
            var start = new MenuItem { Header = L.T("بدء القائمة") };
            start.Click += (_, _) => _manager.SetQueueRunning(q.Name, true);
            var stop = new MenuItem { Header = L.T("إيقاف القائمة") };
            stop.Click += (_, _) => _manager.SetQueueRunning(q.Name, false);
            var schedule = new MenuItem { Header = L.T("جدولة…") };
            schedule.Click += (_, _) => ScheduleWindow.Show(this, q.Name);
            menu.Items.Add(start);
            menu.Items.Add(stop);
            menu.Items.Add(schedule);
            row.ContextMenu = menu;
            _nav.Children.Add(row);
        }
        var newQueue = Look.Button(L.T("قائمة انتظار جديدة"), Look.Icons.Plus, click: NewQueue);
        newQueue.Margin = new Thickness(0, 6, 0, 0);
        newQueue.HorizontalAlignment = HorizontalAlignment.Stretch;
        _nav.Children.Add(newQueue);
        var openRoot = Look.Button(L.T("فتح مجلد التحميلات"), Look.Icons.Folder, click: () => { Directory.CreateDirectory(Settings.Current.DownloadRoot); Look.Open(Settings.Current.DownloadRoot); });
        openRoot.Margin = new Thickness(0, 16, 0, 0);
        openRoot.HorizontalAlignment = HorizontalAlignment.Stretch;
        _nav.Children.Add(openRoot);
        SetFilter(_filter);
        RefreshAd();
    }

    private Button NavItem(string key, string text, string icon, IBrush color)
    {
        var row = new DockPanel();
        var g = Look.Icon(icon, 15, color);
        g.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(g, Dock.Left);
        row.Children.Add(g);
        var count = Look.Text("", 11.5, Look.Muted);
        DockPanel.SetDock(count, Dock.Right);
        row.Children.Add(count);
        row.Children.Add(Look.Text(text, 13));
        _counts[key] = count;
        var b = new Button
        {
            Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(7),
        };
        b.Click += (_, _) => SetFilter(key);
        _navButtons[key] = b;
        return b;
    }

    // ---------------------------------------------------------------- the slide show (IBRA STORE + ads)

    private sealed record Slide(string Key, string? Picture, string? Icon, string Section, string Title, string Text, string? Url, string ButtonText, string? AdId);
    private List<Slide> _slides = [];
    private int _adIndex;
    private DispatcherTimer? _adTimer;
    private static readonly Dictionary<string, Bitmap?> SlideImages = [];

    public void RefreshAd()
    {
        var current = _slides.Count > 0 ? _slides[Math.Min(_adIndex, _slides.Count - 1)].Key : null;
        var slides = StoreCenter.Latest.Select(a => new Slide("app:" + a.Slug, a.Background, a.Icon, a.Category, a.Name, a.Tagline, a.PageUrl,
            L.T("عرض البرنامج") + (L.Lang == "ar" ? " ←" : " →"), null)).ToList();
        var ads = MessageFeed.CurrentAds(MessageCenter.Latest.Count > 0 ? MessageCenter.Latest : MessageFeed.Current(MessageFeed.Cached(), L.Lang, DateTime.UtcNow));
        slides.AddRange(ads.Select(m => new Slide("ad:" + m.Id, m.HasImage ? m.Image : null, null,
            m.Kind == "app" ? L.T("برنامج جديد") : L.T("إعلان"), m.Title, m.Text, m.HasLink ? m.Url : null, L.T("فتح"), m.Id)));
        _slides = slides;
        if (_slides.Count == 0) { _adHost.Content = null; _adHost.IsVisible = false; return; }
        _adHost.IsVisible = true;
        var keep = _slides.FindIndex(s => s.Key == current);
        _adIndex = keep >= 0 ? keep : 0;
        ShowAd();
        if (_adTimer is null)
        {
            _adTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _adTimer.Tick += (_, _) => { if (_slides.Count >= 2 && !_adHost.IsPointerOver) Step(1); };
            _adTimer.Start();
        }
    }

    private void Step(int by)
    {
        if (_slides.Count == 0) return;
        _adIndex = ((_adIndex + by) % _slides.Count + _slides.Count) % _slides.Count;
        ShowAd();
        _adTimer?.Stop();
        _adTimer?.Start();
    }

    /// <summary>A picture from a link or a data: picture, loaded once in the background.</summary>
    private static async Task<Bitmap?> SlideImage(string? src)
    {
        if (string.IsNullOrEmpty(src)) return null;
        if (SlideImages.TryGetValue(src, out var have)) return have;
        Bitmap? bmp = null;
        try
        {
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                bmp = new Bitmap(new MemoryStream(Convert.FromBase64String(src[(src.IndexOf(',') + 1)..])));
            else
            {
                var bytes = await Http.Client.GetByteArrayAsync(src);
                bmp = Bitmap.DecodeToWidth(new MemoryStream(bytes), 360);
            }
        }
        catch (Exception e) { Log.Write($"slide image: {e.Message}"); }
        SlideImages[src] = bmp;
        return bmp;
    }

    private void ShowAd()
    {
        var s = _slides[_adIndex];
        void Go() { if (s.Url is not null) Look.Open(s.Url); }
        var card = new StackPanel();
        var pic = new Grid { Height = 92 };
        var face = new Border
        {
            CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#E3101C"), 0), new GradientStop(Color.Parse("#18181C"), 1) },
            },
        };
        var picture = new Image { Stretch = Stretch.UniformToFill };
        face.Child = picture;
        _ = SlideImage(s.Picture).ContinueWith(t => Dispatcher.UIThread.Post(() => picture.Source = t.Result));
        pic.Children.Add(face);
        if (s.AdId is not null)
        {
            var close = Look.Button("", Look.Icons.Close, click: () => { MessageFeed.CloseAd(s.AdId); RefreshAd(); });
            close.Padding = new Thickness(3);
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Margin = new Thickness(0, 4, 4, 0);
            pic.Children.Add(close);
        }
        if (_slides.Count > 1)
        {
            Button Arrow(string path, int by, HorizontalAlignment side)
            {
                var b = Look.Button("", path, click: () => Step(by));
                b.Padding = new Thickness(2, 6);
                b.Opacity = 0.85;
                b.HorizontalAlignment = side;
                b.VerticalAlignment = VerticalAlignment.Center;
                b.Margin = new Thickness(3, 0);
                return b;
            }
            pic.Children.Add(Arrow("M15.41,16.58L10.83,12L15.41,7.41L14,6L8,12L14,18L15.41,16.58Z", -1, HorizontalAlignment.Left));
            pic.Children.Add(Arrow("M8.59,16.58L13.17,12L8.59,7.41L10,6L16,12L10,18L8.59,16.58Z", 1, HorizontalAlignment.Right));
        }
        card.Children.Add(pic);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Spacing = 6 };
        if (s.Icon is not null)
        {
            var icon = new Image { Width = 30, Height = 30 };
            _ = SlideImage(s.Icon).ContinueWith(t => Dispatcher.UIThread.Post(() => icon.Source = t.Result));
            row.Children.Add(new Border { CornerRadius = new CornerRadius(7), ClipToBounds = true, Child = icon });
        }
        if (s.Section.Length > 0)
            row.Children.Add(new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center, Background = Look.AccentSoft, MaxWidth = 110, Child = Look.Text(s.Section, 10.5, Look.Accent, bold: true) });
        card.Children.Add(row);
        var title = Look.Text(s.Title, 13, bold: true, wrap: true);
        title.Margin = new Thickness(0, 6, 0, 0);
        title.MaxHeight = 38;
        card.Children.Add(title);
        if (s.Text.Length > 0)
        {
            var body = Look.Text(s.Text, 11.5, Look.Muted, wrap: true);
            body.MaxHeight = 32;
            card.Children.Add(body);
        }
        if (s.Url is not null)
        {
            var open = Look.Button(s.ButtonText, primary: true, click: Go);
            open.Margin = new Thickness(0, 8, 0, 0);
            open.HorizontalAlignment = HorizontalAlignment.Stretch;
            open.HorizontalContentAlignment = HorizontalAlignment.Center;
            card.Children.Add(open);
        }
        if (_slides.Count > 1)
        {
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), Spacing = 3 };
            for (var k = 0; k < _slides.Count; k++)
            {
                var n = k;
                var dot = new Border { Width = k == _adIndex ? 12 : 5, Height = 5, CornerRadius = new CornerRadius(2.5), Background = k == _adIndex ? Look.Accent : Look.Line, Cursor = new Cursor(StandardCursorType.Hand) };
                dot.PointerReleased += (_, e) => { e.Handled = true; _adIndex = n; Step(0); };
                dots.Children.Add(dot);
            }
            card.Children.Add(dots);
        }
        var box = Look.CardBox(card, 8);
        box.BorderBrush = Look.Accent;
        _adHost.Content = box;
    }

    // ---------------------------------------------------------------- the list

    private Control BuildList()
    {
        var header = new Grid { ColumnDefinitions = ColumnDefinitions.Parse(Columns), Background = Look.Panel, Height = 30 };
        void Head(int col, string text, string key)
        {
            var b = new Button { Content = Look.Text(text, 12, Look.Muted), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(8, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => { _sortDesc = _sortBy == key ? !_sortDesc : key is "date" or "size"; _sortBy = key; Sync(true); };
            Grid.SetColumn(b, col);
            header.Children.Add(b);
        }
        Head(0, L.T("اسم الملف"), "name");
        Head(1, L.T("الفئة"), "category");
        Head(2, L.T("الحجم"), "size");
        Head(3, L.T("الحالة"), "status");
        Head(4, L.T("الوقت المتبقي"), "eta");
        Head(5, L.T("معدل النقل"), "speed");
        Head(7, L.T("آخر تاريخ"), "date");
        Head(8, L.T("الوصف"), "description");

        _list.ItemsSource = _rows;
        // rows line up with the header: no inner padding around each row
        _list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x)) { Setters = { new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(0)) } });
        _list.SelectionMode = SelectionMode.Multiple;
        _list.Background = Brushes.Transparent;
        _list.ItemTemplate = new FuncDataTemplate<Row>((_, _) => RowView(), supportsRecycling: true);
        _list.DoubleTapped += (_, _) =>
        {
            if (_list.SelectedItem is not Row r) return;
            if (r.Item.Status == DownloadStatus.Completed) OpenFile(r.Item);
            else ProgressWindow.Open(r.Item, _manager);
        };
        _list.SelectionChanged += (_, _) => UpdateDetail();
        // Finished files can be dragged out to the desktop or any folder (moved on the same disk, copied to another).
        FileDrag.Attach(_list, Selected, null, e => e.Source is Visual v
            && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(v, true) is null
            && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ListBoxItem>(v, true) is not null);
        var menu = new ContextMenu();
        menu.Opening += (_, e) => { if (Selected().Count == 0) e.Cancel = true; else FillMenu(menu); };
        _list.ContextMenu = menu;

        var panel = new DockPanel();
        var headBorder = new Border { Child = header, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(headBorder, Dock.Top);
        panel.Children.Add(headBorder);
        panel.Children.Add(_list);
        return panel;
    }

    /// <summary>One row: icon + name, category, size, state with a bar, time left, speed, buttons, date, description.</summary>
    private Control RowView()
    {
        var g = new Grid { ColumnDefinitions = ColumnDefinitions.Parse(Columns), Height = 36 };
        TextBlock Cell(int col, string path, IBrush? fg = null, double size = 12.5, string? brush = null)
        {
            var t = Look.Text("", size, fg);
            t.Margin = new Thickness(8, 0);
            t[!TextBlock.TextProperty] = new Binding(path);
            if (brush is not null) t[!TextBlock.ForegroundProperty] = new Binding(brush);
            ToolTip.SetTip(t, null);
            t[!ToolTip.TipProperty] = new Binding(path);
            Grid.SetColumn(t, col);
            g.Children.Add(t);
            return t;
        }
        var name = new DockPanel { Margin = new Thickness(6, 0) };
        var icon = new PathIcon { Width = 16, Height = 16, Margin = new Thickness(0, 0, 9, 0) };
        icon[!PathIcon.DataProperty] = new Binding(nameof(Row.Glyph));
        icon[!PathIcon.ForegroundProperty] = new Binding(nameof(Row.GlyphBrush));
        DockPanel.SetDock(icon, Dock.Left);
        name.Children.Add(icon);
        var nameText = Look.Text("", 13.5);
        nameText[!TextBlock.TextProperty] = new Binding(nameof(Row.Name));
        nameText[!ToolTip.TipProperty] = new Binding(nameof(Row.Name));
        name.Children.Add(nameText);
        g.Children.Add(name);
        Cell(1, nameof(Row.Category), Look.Muted, 12);
        Cell(2, nameof(Row.Size));
        var state = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
        var stateText = Look.Text("", 12);
        stateText[!TextBlock.TextProperty] = new Binding(nameof(Row.Status));
        stateText[!TextBlock.ForegroundProperty] = new Binding(nameof(Row.StatusBrush));
        stateText[!ToolTip.TipProperty] = new Binding(nameof(Row.Status));
        state.Children.Add(stateText);
        var bar = new ProgressBar { Height = 4, MinHeight = 4, Maximum = 100, Margin = new Thickness(0, 3, 6, 0), Background = Look.Line };
        bar[!ProgressBar.ValueProperty] = new Binding(nameof(Row.Percent));
        bar[!ProgressBar.ForegroundProperty] = new Binding(nameof(Row.BarBrush));
        bar[!IsVisibleProperty] = new Binding(nameof(Row.BarVisible));
        state.Children.Add(bar);
        Grid.SetColumn(state, 3);
        g.Children.Add(state);
        Cell(4, nameof(Row.Eta));
        Cell(5, nameof(Row.Speed), Look.Gold);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        Button Act(string path, IBrush color, string? visible, Action<Row> act)
        {
            var b = new Button { Content = Look.Icon(path, 12, color), Padding = new Thickness(6, 5), Background = Look.Card, BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
            if (visible is not null) b[!IsVisibleProperty] = new Binding(visible);
            b.Click += (s, e) => { e.Handled = true; if ((s as Control)?.DataContext is Row r) { act(r); Sync(); } };
            actions.Children.Add(b);
            return b;
        }
        Act(Look.Icons.Pause, Look.Ink, nameof(Row.PauseVisible), r => _manager.Pause(r.Item));
        Act(Look.Icons.Play, Look.Green, nameof(Row.ResumeVisible), r => _manager.Resume(r.Item));
        Act(Look.Icons.Folder, Look.Ink, nameof(Row.FolderVisible), r => Look.ShowInFinder(r.Item.FullPath));
        Act(Look.Icons.Close, Look.Red, null, r => { _list.SelectedItem = r; Delete(); });
        Grid.SetColumn(actions, 6);
        g.Children.Add(actions);
        Cell(7, nameof(Row.Date), Look.Muted, 12);
        Cell(8, nameof(Row.Description), Look.Muted, 12);
        return g;
    }

    /// <summary>The right-click menu on a download (like IDM).</summary>
    private void FillMenu(ContextMenu m)
    {
        m.Items.Clear();
        void Add(string text, string icon, Action a, bool enabled = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = enabled, Icon = Look.Icon(icon, 13, Look.Muted) };
            mi.Click += (_, _) => a();
            m.Items.Add(mi);
        }
        void Sep() => m.Items.Add(new Separator());
        var sel = Selected();
        var one = sel.FirstOrDefault();
        if (one is null) return;
        var done = one.Status == DownloadStatus.Completed;
        var exists = done && File.Exists(one.FullPath);
        if (done) Add(L.T("فتح"), Look.Icons.File, OpenSelectedFile, exists);
        if (done) Add(L.T("فتح باستخدام…"), Look.Icons.File, () => OpenWith(one.FullPath), exists);
        Add(L.T("فتح المجلد"), Look.Icons.Folder, OpenSelectedFolder);
        if (!done) Add(L.T("عرض نافذة التقدّم"), Look.Icons.Download, () => ProgressWindow.Open(one, _manager));
        if (sel.Count == 1 && one.Kind == DownloadKind.Torrent) Add(L.T("اختيار الملفات…"), Look.Icons.File, () => TorrentWindow.Edit(one));
        Sep();
        if (sel.Any(i => i.Status is DownloadStatus.Paused or DownloadStatus.Error or DownloadStatus.Queued))
            Add(L.T("استئناف"), Look.Icons.Play, () => ForSelected(i => _manager.Resume(i)));
        if (sel.Any(i => i.IsActive || i.Status == DownloadStatus.Queued))
            Add(L.T("إيقاف"), Look.Icons.Pause, () => ForSelected(i => _manager.Pause(i)));
        if (sel.Any(i => i.Seeding))
            Add(L.T("إيقاف المشاركة"), Look.Icons.Pause, () => { foreach (var i in sel.Where(i => i.Seeding)) _ = Torrents.StopAsync(i, forget: false); Sync(); });
        Add(L.T("إعادة التحميل من البداية"), Look.Icons.Refresh, () => ForSelected(i => _manager.Redownload(i)));
        m.Items.Add(QueueTargets(L.T("نقل إلى قائمة")));
        Sep();
        Add(L.T("نسخ رابط التحميل"), Look.Icons.Link, () => _ = Look.SetClipboard(this, string.Join(Environment.NewLine, sel.Select(i => i.Url))));
        var page = one.PageUrl ?? one.Request?.Referrer;
        if (!string.IsNullOrEmpty(page) && page != one.Url) Add(L.T("نسخ رابط الصفحة"), Look.Icons.Link, () => _ = Look.SetClipboard(this, page));
        Add(L.T("فتح صفحة التحميل بالمتصفح"), Look.Icons.Link, () => Look.Open(string.IsNullOrEmpty(page) ? one.Url : page));
        Add(L.T("نسخ مسار الملف"), Look.Icons.File, () => _ = Look.SetClipboard(this, string.Join(Environment.NewLine, sel.Select(i => i.FullPath))));
        if (sel.Count == 1 && !_manager.IsRunning(one)) Add(L.T("إعادة تسمية…"), Look.Icons.File, () => _ = Rename(one));
        Sep();
        Add(L.T("حذف…"), Look.Icons.Delete, Delete);
        Sep();
        if (sel.Count == 1) Add(L.T("خصائص"), Look.Icons.Info, () => PropertiesWindow.Show(this, one));
    }

    /// <summary>"Open with…": Finder's chooser is not reachable from outside, so the file is shown in Finder
    /// (right-click there → Open With).</summary>
    private static void OpenWith(string file) => Look.ShowInFinder(file);

    private async Task Rename(DownloadItem item)
    {
        var name = await Dialogs.AskText(this, L.T("إعادة تسمية"), L.T("الاسم الجديد للملف"), item.FileName);
        if (string.IsNullOrWhiteSpace(name)) return;
        name = FileNames.Clean(name.Trim());
        if (name == item.FileName) return;
        var target = Path.Combine(item.Folder, name);
        if (File.Exists(target)) { await Look.Message(this, L.T("إعادة تسمية"), L.T("يوجد ملف بنفس الاسم في هذا المجلد.")); return; }
        try
        {
            if (File.Exists(item.FullPath)) File.Move(item.FullPath, target);
            else if (File.Exists(item.PartPath)) File.Move(item.PartPath, target + ".ibdmpart");
            item.FileName = name;
            _manager.Save();
            Sync();
        }
        catch (Exception e) { await Look.Message(this, L.T("إعادة تسمية"), e.Message); }
    }

    // ---------------------------------------------------------------- keeping the list current

    public void Select(DownloadItem item)
    {
        if ((item.Kind == DownloadKind.Torrent) != (_filter == "torrent")) SetFilter(item.Kind == DownloadKind.Torrent ? "torrent" : "all");
        Sync(true);
        if (_byId.TryGetValue(item.Id, out var row)) { _list.SelectedItem = row; _list.ScrollIntoView(row); }
    }

    private void Sync() => Sync(false);

    public void Sync(bool resort)
    {
        var items = _manager.Items;
        foreach (var i in items) if (!_byId.ContainsKey(i.Id)) _byId[i.Id] = new Row(i);
        var ids = items.Select(i => i.Id).ToHashSet();
        foreach (var gone in _byId.Keys.Where(k => !ids.Contains(k)).ToList()) _byId.Remove(gone);

        var wanted = Sorted(_byId.Values.Where(Matches)).ToList();
        if (!wanted.SequenceEqual(_rows))
        {
            var selected = _list.SelectedItems?.Cast<Row>().ToList() ?? [];
            _rows.Clear();
            foreach (var r in wanted) _rows.Add(r);
            foreach (var r in selected.Where(_rows.Contains)) _list.SelectedItems!.Add(r);
        }
        foreach (var r in _rows) r.Refresh();

        var torrents = items.Count(i => i.Kind == DownloadKind.Torrent);
        Count("torrent", torrents);
        var plain = items.Where(i => i.Kind != DownloadKind.Torrent).ToList(); // the other sections count ordinary downloads only
        Count("all", plain.Count);
        Count("active", plain.Count(i => i.IsActive || i.Status == DownloadStatus.Queued));
        Count("unfinished", plain.Count(i => i.Status != DownloadStatus.Completed));
        Count("done", plain.Count(i => i.Status == DownloadStatus.Completed));
        foreach (var c in Settings.Current.Categories) Count("cat:" + c.Name, plain.Count(i => i.Category == c.Name));
        foreach (var q in Settings.Current.Queues) Count("queue:" + q.Name, plain.Count(i => i.QueueName == q.Name));

        var active = items.Count(i => i.IsActive);
        _speed.Text = active > 0 ? L.F("⬇ {0} قيد التحميل", active) + "   " + Fmt.Speed(_manager.TotalSpeed) : "";
        Title = active > 0 && items.FirstOrDefault(i => i.Status == DownloadStatus.Downloading) is { TotalBytes: > 0 } a
            ? $"{a.Percent:0}% — {MacApp.ProductName} {MacApp.Version}" : $"{MacApp.ProductName} {MacApp.Version}";
        MacApp.Instance.Tray?.SetTooltip(active > 0 ? MacApp.ProductName + " — " + L.T("يوجد تحميل جارٍ") : MacApp.ProductName);

        var server = MacApp.Instance.Server;
        if (server is null) { _extStatus.Text = L.T("خادم الإضافة متوقف"); _extDot.Fill = Look.Red; }
        else if ((DateTime.Now - server.LastExtensionContact).TotalMinutes < 3) { _extStatus.Text = L.T("إضافة المتصفح متصلة"); _extDot.Fill = Look.Green; }
        else { _extStatus.Text = L.T("إضافة المتصفح غير متصلة — اضغط لتثبيتها"); _extDot.Fill = Look.Muted; }

        _empty.IsVisible = _rows.Count == 0;
        UpdateDetail();
    }

    private IEnumerable<Row> Sorted(IEnumerable<Row> rows)
    {
        Func<Row, object?> key = _sortBy switch
        {
            "name" => r => r.Item.FileName,
            "category" => r => r.Item.Category,
            "size" => r => r.Item.TotalBytes,
            "description" => r => r.Description,
            "speed" => r => r.Item.Speed,
            "status" => r => r.Item.Status,
            "eta" => r => r.Item.Speed > 0 ? (r.Item.TotalBytes - r.Item.Downloaded) / r.Item.Speed : double.MaxValue,
            _ => r => r.Item.Added,
        };
        return _sortDesc ? rows.OrderByDescending(key) : rows.OrderBy(key);
    }

    private void Count(string key, int n)
    {
        if (_counts.TryGetValue(key, out var t)) t.Text = n > 0 ? n.ToString() : "";
    }

    private void UpdateDetail()
    {
        var sel = Selected();
        if (sel.Count != 1) { _detail.Text = sel.Count > 1 ? L.F("تم تحديد {0} تحميلات", sel.Count) : MacApp.ProductName; return; }
        var i = sel[0];
        var where = i.Status == DownloadStatus.Completed ? i.FullPath : i.Folder;
        var q = i.Quality is not null ? L.F("الجودة: {0}   •   ", i.Quality) : "";
        var conn = i.Kind == DownloadKind.File && i.Resumable && i.Status == DownloadStatus.Downloading ? L.F("الاتصالات: {0}   •   ", i.Segments.Count(s => !s.Finished)) : "";
        _detail.Text = L.F("{0}{1}المكان: {2}   •   الرابط: {3}", q, conn, where, i.PageUrl ?? i.Url) + (i.Error is { Length: > 0 } e && i.Status == DownloadStatus.Error ? $"   •   {e}" : "");
    }

    private bool Matches(Row r)
    {
        var i = r.Item;
        // torrents live only in their own section «التورنت»; every other section is the ordinary downloads
        if ((i.Kind == DownloadKind.Torrent) != (_filter == "torrent")) return false;
        var ok = _filter switch
        {
            "all" => true,
            "active" => i.IsActive || i.Status == DownloadStatus.Queued,
            "unfinished" => i.Status != DownloadStatus.Completed,
            "done" => i.Status == DownloadStatus.Completed,
            "torrent" => i.Kind == DownloadKind.Torrent,
            _ when _filter.StartsWith("cat:") => i.Category == _filter[4..],
            _ when _filter.StartsWith("queue:") => i.QueueName == _filter[6..],
            _ => true,
        };
        var q = _search.Text?.Trim() ?? "";
        return ok && (q.Length == 0 || i.FileName.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Url.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    // ---------------------------------------------------------------- actions

    private List<DownloadItem> Selected() => _list.SelectedItems?.Cast<Row>().Select(r => r.Item).ToList() ?? [];

    private void ForSelected(Action<DownloadItem> a)
    {
        var sel = Selected();
        if (sel.Count == 0) { _ = Look.Message(this, L.T("لم يتم تحديد تحميل"), L.T("اختر تحميلاً من القائمة أولاً.")); return; }
        foreach (var i in sel) a(i);
        Sync();
    }

    public async void AddUrl()
    {
        var url = await AddUrlDialog.Ask(this);
        if (url is null) return;
        if (Torrents.IsMagnet(url)) { TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = url }); return; }
        if (url.Contains("/playlist?", StringComparison.OrdinalIgnoreCase) && YtDlp.IsPlaylistUrl(url)) { BatchWindow.ShowPlaylist(this, _manager, url); return; }
        if (Pinterest.IsBoardLink(url)) { PinterestWindow.Show(this, _manager, url); return; }
        Capture.Handle(new CaptureRequest { Kind = "link", Url = url, QueueName = CurrentQueueName() });
    }

    public async void AddVideo()
    {
        var url = await AddUrlDialog.Ask(this, video: true);
        if (url is null) return;
        if (url.Contains("/playlist?", StringComparison.OrdinalIgnoreCase) && YtDlp.IsPlaylistUrl(url)) { BatchWindow.ShowPlaylist(this, _manager, url); return; }
        if (Pinterest.IsBoardLink(url)) { PinterestWindow.Show(this, _manager, url); return; }
        Capture.Handle(new CaptureRequest { Kind = "media", Url = url, PageUrl = url, QueueName = CurrentQueueName() });
    }

    private string CurrentQueueName() => _filter.StartsWith("queue:") ? _filter[6..] : Settings.Current.Queues.FirstOrDefault(q => q.IsRunning)?.Name ?? Settings.DefaultQueueName;

    private void NewQueue() => _ = CreateQueue();

    private async Task<string?> CreateQueue()
    {
        var name = await Dialogs.AskText(this, L.T("قائمة انتظار جديدة"), L.T("اسم القائمة"), "");
        if (string.IsNullOrWhiteSpace(name)) return null;
        _manager.CreateQueue(name.Trim());
        return Settings.Current.Queues.FirstOrDefault(q => string.Equals(q.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))?.Name ?? name.Trim();
    }

    public void OpenSettings() => _ = new SettingsWindow(_manager).ShowDialog(this);

    private void OpenSelectedFile()
    {
        var i = Selected().FirstOrDefault();
        if (i is null) return;
        if (i.Status != DownloadStatus.Completed) { _ = Look.Message(this, L.T("الملف غير مكتمل"), L.T("انتظر حتى يكتمل التحميل.")); return; }
        OpenFile(i);
    }

    private void OpenFile(DownloadItem i)
    {
        if (File.Exists(i.FullPath) || Directory.Exists(i.FullPath)) Look.Open(i.FullPath);
        else _ = Look.Message(this, L.T("الملف غير موجود"), L.F("ربما تم نقله أو حذفه:\n{0}", i.FullPath));
    }

    private void OpenSelectedFolder()
    {
        var i = Selected().FirstOrDefault();
        if (i is null) { Directory.CreateDirectory(Settings.Current.DownloadRoot); Look.Open(Settings.Current.DownloadRoot); return; }
        if (i.Status == DownloadStatus.Completed) Look.ShowInFinder(i.FullPath);
        else { Directory.CreateDirectory(i.Folder); Look.Open(i.Folder); }
    }

    private async void Delete()
    {
        var sel = Selected();
        if (sel.Count == 0) return;
        var what = sel.Count == 1 ? $"«{sel[0].FileName}»" : L.F("{0} تحميلات", sel.Count);
        var anyDone = sel.Any(i => i.Status == DownloadStatus.Completed);
        var choice = anyDone
            ? await Look.Ask(this, L.T("حذف"), L.F("هل تريد حذف {0} من القائمة؟", what), L.T("حذف من القائمة فقط"), L.T("حذف مع الملف من الجهاز"), L.T("إلغاء"))
            : await Look.Ask(this, L.T("حذف"), L.F("هل تريد حذف {0}؟ سيتم حذف الجزء غير المكتمل.", what), L.T("حذف"), L.T("إلغاء")) switch { 0 => 0, _ => 2 };
        if (choice is < 0 or 2) return;
        foreach (var i in sel) await _manager.RemoveAsync(i, deleteFile: choice == 1);
        Sync();
    }

    private async void DeleteCompleted()
    {
        var done = _manager.Items.Where(i => i.Status == DownloadStatus.Completed).ToList();
        if (done.Count == 0) { await Look.Message(this, L.T("حذف المكتملة"), L.T("لا توجد تحميلات مكتملة في القائمة.")); return; }
        var choice = await Look.Ask(this, L.T("حذف المكتملة"), L.F("هل تريد حذف {0} من القائمة؟", L.F("{0} تحميلات مكتملة", done.Count)),
            L.T("حذف من القائمة فقط"), L.T("حذف مع الملف من الجهاز"), L.T("إلغاء"));
        if (choice is < 0 or 2) return;
        foreach (var i in done) await _manager.RemoveAsync(i, deleteFile: choice == 1);
        Sync();
    }

    private async void OnKey(object? sender, KeyEventArgs e)
    {
        var cmd = e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if ((e.Key == Key.Delete || e.Key == Key.Back && cmd) && !_search.IsFocused) { Delete(); e.Handled = true; }
        else if (e.Key == Key.N && cmd) { AddUrl(); e.Handled = true; }
        else if (e.Key == Key.V && cmd && !_search.IsFocused)
        {
            e.Handled = true;
            var text = (await Look.GetClipboard(this)).Trim();
            if (BatchWindow.Links(text).Count > 1) { BatchWindow.ShowLinks(this, _manager, string.Join(Environment.NewLine, BatchWindow.Links(text))); return; }
            if (Pinterest.IsBoardLink(text)) { PinterestWindow.Show(this, _manager, text); return; }
            if (Torrents.IsMagnet(text)) { TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = text }); return; }
            if (Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http")) Capture.Handle(new CaptureRequest { Kind = "link", Url = text });
        }
        else if (e.Key == Key.A && cmd && !_search.IsFocused) { _list.SelectAll(); e.Handled = true; }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (MacApp.Instance.Quitting) return;
        // Like other Mac apps: closing the window keeps the app running (in the menu bar), so the browser's
        // downloads still arrive; "Quit" in the menu bar icon (or Cmd+Q) ends it.
        e.Cancel = true;
        if (Settings.Current.MinimizeToTray) Hide();
        else MacApp.Instance.Quit();
    }
}
