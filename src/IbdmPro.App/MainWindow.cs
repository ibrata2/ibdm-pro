using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IbdmPro.Core;

namespace IbdmPro.App;

/// <summary>One row of the download list.</summary>
public sealed class Row : INotifyPropertyChanged
{
    public DownloadItem Item { get; }
    public Row(DownloadItem item) { Item = item; }
    public event PropertyChangedEventHandler? PropertyChanged;

    private Category Cat => Settings.Current.CategoryNamed(Item.Category) ?? Settings.Current.CategoryFor(Item.FileName);
    public string Name => Item.FileName;
    public FlowDirection NameFlow => Ui.DirectionOf(Item.FileName);
    public string Glyph => Item.Kind == DownloadKind.Torrent ? "\uE968" : Cat.Icon;
    public Brush GlyphBrush => Item.Kind == DownloadKind.Torrent ? Theme.Green : Theme.Br(Cat.Color);
    public string Size => Item.TotalBytes > 0 ? Fmt.Size(Item.TotalBytes) : (Item.Downloaded > 0 ? Fmt.Size(Item.Downloaded) : "—");
    public double Percent => Item.Percent;
    public string PercentText => Item.Status == DownloadStatus.Completed ? "100%" : Item.TotalBytes > 0 ? $"{Item.Percent:0.#}%" : (Item.Downloaded > 0 ? Fmt.Size(Item.Downloaded) : "");
    public string Speed => Item.Status == DownloadStatus.Downloading ? Fmt.Speed(Item.Speed) : "";
    public string Eta => Item.Status == DownloadStatus.Downloading && Item.TotalBytes > 0 ? Fmt.Eta(Item.TotalBytes - Item.Downloaded, Item.Speed) : "";
    public string Status => Item.Status == DownloadStatus.Error ? L.T("خطأ — ") + Item.Error
        : Item.Status == DownloadStatus.Completed ? Item.StatusText
        // the percentage first (kept left-to-right, so "61.3%" never turns into "%61.3"), then the state
        : Item.TotalBytes > 0 && Item.Downloaded > 0 ? $"\u2066{Item.Percent:0.#}%\u2069  {Item.StatusText}" : Item.StatusText;
    /// <summary>The small bar under the state: shown while a download with a known size is not finished.</summary>
    public Visibility BarVisible => Item.Status is not (DownloadStatus.Completed or DownloadStatus.Error) && Item.TotalBytes > 0 && Item.Downloaded > 0
        ? Visibility.Visible : Visibility.Collapsed;
    public string Category => Item.Kind == DownloadKind.Torrent ? L.T("تورنت") : L.T(Item.Category);
    public string Description => Item.Description ?? Item.Quality ?? "";
    public Brush StatusBrush => Item.Status switch
    {
        DownloadStatus.Completed => Theme.Green,
        DownloadStatus.Error => Theme.Red,
        DownloadStatus.Downloading or DownloadStatus.Processing => Theme.Gold,
        _ => Theme.Muted,
    };
    public Brush BarBrush => Item.Status switch
    {
        DownloadStatus.Completed => Theme.Green,
        DownloadStatus.Error => Theme.Red,
        DownloadStatus.Paused => Theme.Muted,
        _ => Theme.ProgressFill,
    };
    public bool Indeterminate => Item.Status == DownloadStatus.Processing || (Item.Status == DownloadStatus.Downloading && Item.TotalBytes <= 0);
    public string Date => (Item.Finished ?? Item.Added).ToString("yyyy/MM/dd HH:mm");
    // which row buttons show
    public Visibility PauseVisible => Item.IsActive || Item.Status == DownloadStatus.Queued ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ResumeVisible => Item.Status is DownloadStatus.Paused or DownloadStatus.Error ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FolderVisible => Item.Status == DownloadStatus.Completed ? Visibility.Visible : Visibility.Collapsed;

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

public sealed class MainWindow : Window
{
    private readonly DownloadManager _manager;
    private readonly ObservableCollection<Row> _rows = [];
    private readonly ListView _list = new();
    private readonly ICollectionView _view;
    private readonly TextBox _search = Ui.Input();
    private readonly StackPanel _nav = new() { Margin = new Thickness(10, 12, 10, 12) };
    private readonly Dictionary<string, TextBlock> _counts = [];
    private readonly TextBlock _empty = Ui.Text(L.T("لا توجد تحميلات هنا بعد.\nاضغط «إضافة رابط» أو حمّل أي ملف من المتصفح وسيلتقطه IBDM Pro."), 14, Theme.Muted, wrap: TextWrapping.Wrap);
    private readonly TextBlock _extStatus = Ui.Text("", 12, Theme.Muted);
    private readonly TextBlock _extDot = Ui.Glyph("", 10, Theme.Muted);
    private readonly TextBlock _speed = Ui.Text("", 12, Theme.Gold);
    private readonly TextBlock _speedValue = Ui.Ltr("", 12, Theme.Gold, bold: true);
    private readonly TextBlock _detail = Ui.Text("", 12, Theme.Muted);

    private readonly Border _updateBanner = new() { Visibility = Visibility.Collapsed };

    /// <summary>Marks the toolbar's update button and shows a banner when a newer version was found in the background.</summary>
    public void ShowUpdateBadge(string version)
    {
        var row = new DockPanel { Margin = new Thickness(14, 8, 14, 8) };
        var close = Ui.Button("", "\uE711", Theme.ToolButton, () => _updateBanner.Visibility = Visibility.Collapsed);
        close.Padding = new Thickness(8, 4, 8, 4);
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        var go = Ui.Button(L.T("تحديث الآن"), "\uE896", Theme.PrimaryButton, () => Updater.ShowWindow(this));
        go.Padding = new Thickness(14, 5, 14, 5);
        go.Margin = new Thickness(8, 0, 8, 0);
        DockPanel.SetDock(go, Dock.Right);
        row.Children.Add(go);
        var icon = Ui.Glyph("\uE895", 16, Theme.Gold);
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(Ui.Text(L.F("يتوفر إصدار جديد من IBDM Pro: {0}", version), 13, Theme.Ink, bold: true));
        _updateBanner.Child = row;
        _updateBanner.Background = Theme.GoldSoft;
        _updateBanner.BorderBrush = Theme.Gold;
        _updateBanner.BorderThickness = new Thickness(0, 0, 0, 1);
        _updateBanner.Visibility = Visibility.Visible;
    }
    private string _filter = "all";
    private string _sortBy = "date";
    private bool _sortDesc = true;

    public MainWindow(DownloadManager manager)
    {
        _manager = manager;
        Ui.Setup(this, $"{Program.ProductName} {Program.Version}", 1280, 720);
        MinWidth = 820;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = o => Matches((Row)o);

        var root = new DockPanel();
        var toolbar = Toolbar();
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        DockPanel.SetDock(_updateBanner, Dock.Top);
        root.Children.Add(_updateBanner);
        var status = StatusBar();
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);

        // The ad card stays pinned at the bottom of the side bar (always visible); the rest scrolls above it.
        var side = new DockPanel();
        _adHost.Margin = new Thickness(10, 6, 10, 10);
        DockPanel.SetDock(_adHost, Dock.Bottom);
        side.Children.Add(_adHost);
        side.Children.Add(new ScrollViewer { Content = _nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var sidebar = new Border { Width = 180, Background = Theme.Panel, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = side };
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);
        BuildNav();

        var detailBar = new Border { Background = Theme.Panel, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 6, 14, 6), Child = _detail };
        DockPanel.SetDock(detailBar, Dock.Bottom);
        root.Children.Add(detailBar);

        BuildList();
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.TextAlignment = TextAlignment.Center;
        _empty.IsHitTestVisible = false;
        var center = new Grid();
        center.Children.Add(_list);
        center.Children.Add(_empty);
        root.Children.Add(center);
        Content = root;

        _manager.ListChanged += () => Dispatcher.BeginInvoke(Sync);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Sync();
        timer.Start();
        Sync();

        Closing += OnClosing;
        PreviewKeyDown += OnKey;
        // A .torrent file dropped on the window opens the torrent window.
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            if (FileDrag.Busy) { e.Effects = DragDropEffects.None; e.Handled = true; return; } // our own file being dragged out
            if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Any(Torrents.IsTorrentFile)) { e.Effects = DragDropEffects.Copy; e.Handled = true; }
        };
        Drop += (_, e) =>
        {
            if (FileDrag.Busy || e.Data.GetData(DataFormats.FileDrop) is not string[] f) return;
            foreach (var t in f.Where(Torrents.IsTorrentFile)) TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = t });
            e.Handled = true;
        };
        Settings.Changed += () => Dispatcher.BeginInvoke(() => { BuildNav(); Sync(); });
    }

    // ---------- layout ----------

    private UIElement Toolbar()
    {
        MenuItem Command(string title, Action action)
        {
            var item = new MenuItem { Header = L.T(title), Padding = new Thickness(9, 4, 9, 4) };
            item.Click += (_, _) => action();
            return item;
        }

        // Arabic: the menus start on the right, like the rest of the window.
        var menus = new Menu { Height = 29, Background = Theme.Panel, FlowDirection = FlowDirection.LeftToRight, Padding = new Thickness(4, 0, 4, 0) };
        var tasks = new MenuItem { Header = L.T("المهام") };
        tasks.Items.Add(Command("تحميل جديد", AddUrl));
        tasks.Items.Add(Command("تحميل فيديو من رابط…", AddVideo));
        tasks.Items.Add(Command("روابط متعددة…", () => BatchWindow.ShowLinks(this, _manager)));
        tasks.Items.Add(Command("ألبوم Pinterest…", () => PinterestWindow.Show(this, _manager)));
        tasks.Items.Add(Command("إضافة تورنت…", () => TorrentWindow.Open()));
        tasks.Items.Add(Command("بحث التورنت…", () => TorrentSearchWindow.Open()));
        tasks.Items.Add(Command("قائمة انتظار جديدة…", NewQueue));
        tasks.Items.Add(new Separator());
        tasks.Items.Add(Command("خروج", Close));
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
        queues.Items.Add(new MenuItem()); // filled when opened, so new queues appear
        queues.SubmenuOpened += (_, e) => { if (ReferenceEquals(e.OriginalSource, queues)) FillQueueItems(queues.Items); };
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
        help.Items.Add(Command("حول", () => new AboutWindow { Owner = this }.ShowDialog()));
        var registration = new MenuItem { Header = L.T("التسجيل") };
        registration.Items.Add(new MenuItem { Header = L.T("البرنامج مجاني وكامل"), IsEnabled = false });
        registration.Items.Add(new Separator());
        registration.Items.Add(Command("موقع البرامج", () => Ui.Open(Updater.Page)));
        registration.Items.Add(Command("للمزيد من البرامج على تيليغرام", () => Ui.Open("https://t.me/ibraprogram")));
        registration.Items.Add(Command("تيك توك", () => Ui.Open("https://www.tiktok.com/@ibraprogram")));
        menus.Items.Add(tasks);
        menus.Items.Add(file);
        menus.Items.Add(downloads);
        menus.Items.Add(queues);
        menus.Items.Add(view);
        menus.Items.Add(help);
        menus.Items.Add(registration);

        // Like the menus: in Arabic the buttons start on the right ("إضافة رابط" first), in English on the left.
        var dir = FlowDirection.LeftToRight;
        var tools = new DockPanel { Height = 72, LastChildFill = false, Background = Theme.Panel, FlowDirection = dir };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0), FlowDirection = dir };
        buttons.Children.Add(Ui.Tool(L.T("إضافة رابط"), "", AddUrl));
        buttons.Children.Add(Ui.Tool(L.T("تحميل فيديو"), "\uE714", AddVideo, Theme.Red));
        buttons.Children.Add(Ui.Tool(L.T("روابط متعددة"), "\uE8FD", () => BatchWindow.ShowLinks(this, _manager), Theme.Ink));
        buttons.Children.Add(Ui.Tool(L.T("ألبوم Pinterest"), "\uE91B", () => PinterestWindow.Show(this, _manager), Theme.Red));
        buttons.Children.Add(Ui.Tool(L.T("تورنت"), "\uE968", () => TorrentWindow.Open(), Theme.Green));
        buttons.Children.Add(Ui.Tool(L.T("استئناف"), "", () => ForSelected(i => _manager.Resume(i)), Theme.Green));
        buttons.Children.Add(Ui.Tool(L.T("إيقاف"), "", () => ForSelected(i => _manager.Pause(i)), Theme.Ink));
        buttons.Children.Add(Ui.Tool(L.T("إيقاف الكل"), "", _manager.PauseAll, Theme.Ink));
        buttons.Children.Add(Ui.Tool(L.T("حذف"), "", Delete, Theme.Red));
        buttons.Children.Add(Ui.Tool(L.T("حذف المكتملة"), "", DeleteCompleted, Theme.Red));
        buttons.Children.Add(Separator());
        buttons.Children.Add(Ui.Tool(L.T("البحث عن تحديث"), "\uE895", () => Updater.ShowWindow(this), Theme.Green));
        buttons.Children.Add(Ui.Tool(L.T("خيارات"), "", OpenSettings, Theme.Ink));
        buttons.Children.Add(QueueTools());
        var searchBox = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 12, 0) };
        searchBox.Children.Add(_search);
        _search.Width = 190;
        _search.ToolTip = L.T("بحث");
        _search.FlowDirection = FlowDirection.RightToLeft;
        _search.TextChanged += (_, _) => _view.Refresh();
        DockPanel.SetDock(searchBox, Dock.Right);
        tools.Children.Add(searchBox);
        DockPanel.SetDock(buttons, Dock.Left);
        tools.Children.Add(buttons);

        var layout = new StackPanel { Background = Theme.Panel };
        layout.Children.Add(menus);
        layout.Children.Add(new Border { Height = 1, Background = Theme.Line });
        layout.Children.Add(tools);
        return new Border { Child = layout, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    private UIElement QueueTools()
    {
        var menu = new ContextMenu { FlowDirection = FlowDirection.LeftToRight };
        var button = Ui.Tool(L.T("قوائم الانتظار"), "", () => { RefreshQueueMenu(menu); menu.IsOpen = true; });
        button.ContextMenu = menu;
        button.ContextMenuOpening += (_, _) => RefreshQueueMenu(menu);
        return button;
    }

    private void RefreshQueueMenu(ContextMenu menu) => FillQueueItems(menu.Items);

    /// <summary>"Move to queue / add to queue": a sub-menu listing the queues (built when opened).</summary>
    private MenuItem QueueTargets(string title)
    {
        var parent = new MenuItem { Header = title };
        parent.Items.Add(new MenuItem());
        parent.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, parent)) return;
            parent.Items.Clear();
            foreach (var q in Settings.Current.Queues)
            {
                var target = new MenuItem { Header = q.Name };
                target.Click += (_, _) => { _manager.MoveToQueue(Selected(), q.Name); Sync(); };
                parent.Items.Add(target);
            }
            parent.Items.Add(new Separator());
            var create = new MenuItem { Header = L.T("قائمة انتظار جديدة…") };
            create.Click += (_, _) =>
            {
                var sel = Selected();
                var name = CreateQueue();
                if (name is not null && sel.Count > 0) { _manager.MoveToQueue(sel, name); Sync(); }
            };
            parent.Items.Add(create);
        };
        return parent;
    }

    private void FillQueueItems(ItemCollection items)
    {
        var menu = new { Items = items };
        menu.Items.Clear();
        var startAll = new MenuItem { Header = L.T("بدء كل القوائم") };
        startAll.Click += (_, _) => { foreach (var q in Settings.Current.Queues) _manager.SetQueueRunning(q.Name, true); };
        menu.Items.Add(startAll);
        var stopAll = new MenuItem { Header = L.T("إيقاف كل القوائم") };
        stopAll.Click += (_, _) => { foreach (var q in Settings.Current.Queues) _manager.SetQueueRunning(q.Name, false); };
        menu.Items.Add(stopAll);
        menu.Items.Add(new Separator());
        foreach (var q in Settings.Current.Queues)
        {
            var parent = new MenuItem { Header = q.Name };
            var start = new MenuItem { Header = L.T("بدء القائمة") };
            start.Click += (_, _) => _manager.SetQueueRunning(q.Name, true);
            var stop = new MenuItem { Header = L.T("إيقاف القائمة") };
            stop.Click += (_, _) => _manager.SetQueueRunning(q.Name, false);
            parent.Items.Add(start);
            parent.Items.Add(stop);
            var schedule = new MenuItem { Header = L.T("جدولة…") };
            schedule.Click += (_, _) => ScheduleWindow.Show(this, q.Name);
            parent.Items.Add(schedule);
            menu.Items.Add(parent);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(QueueTargets(L.T("إضافة المحدد إلى قائمة الانتظار")));
        var create = new MenuItem { Header = L.T("قائمة انتظار جديدة…") };
        create.Click += (_, _) => NewQueue();
        menu.Items.Add(create);
    }

    private static UIElement Separator() => new Border { Width = 1, Height = 44, Background = Theme.Line, Margin = new Thickness(6, 10, 6, 10), VerticalAlignment = VerticalAlignment.Center };

    internal void SetFilter(string filter)
    {
        _filter = filter;
        foreach (var button in _nav.Children.OfType<RadioButton>())
            if (button.Tag?.ToString() == filter) { button.IsChecked = true; break; }
        _view.Refresh();
        UpdateEmpty();
    }

    private UIElement StatusBar()
    {
        var bar = new DockPanel { Background = Theme.Panel, LastChildFill = false };
        // one Arabic phrase made of two pieces: read right to left inside its own box
        var credit = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 5, 14, 5), FlowDirection = L.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        credit.Children.Add(Ui.Text(L.T("برمجة و تطوير "), 12, Theme.Muted));
        credit.Children.Add(Ui.Text(L.T("ابراهيم الخزرجي"), 12, Theme.Gold, bold: true));
        DockPanel.SetDock(credit, Dock.Left);
        bar.Children.Add(credit);

        var ext = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 5, 14, 5), Cursor = Cursors.Hand, Background = Brushes.Transparent };
        _extDot.Margin = new Thickness(0, 0, 6, 0);
        ext.Children.Add(_extDot);
        ext.Children.Add(_extStatus);
        ext.MouseLeftButtonUp += (_, _) => ExtensionGuide.Show(this);
        DockPanel.SetDock(ext, Dock.Right);
        bar.Children.Add(ext);
        var speed = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 5, 14, 5) };
        _speedValue.Margin = new Thickness(8, 0, 0, 0);
        speed.Children.Add(_speed);
        speed.Children.Add(_speedValue);
        DockPanel.SetDock(speed, Dock.Right);
        bar.Children.Add(speed);
        return new Border { Child = bar, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
    }

    private void BuildNav()
    {
        _nav.Children.Clear();
        _counts.Clear();
        _nav.Children.Add(NavItem("all", L.T("كل التحميلات"), "", Theme.Gold));
        _nav.Children.Add(NavItem("torrent", L.T("التورنت"), "\uE968", Theme.Green));
        // the torrent search (a button, not a filter): games, movies, series, programs…
        var searchRow = new DockPanel();
        var sg = Ui.Glyph("\uE721", 14, Theme.Green);
        sg.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(sg, Dock.Left);
        searchRow.Children.Add(sg);
        searchRow.Children.Add(Ui.Text(L.T("بحث التورنت"), 13));
        var searchNav = new Button { Style = Theme.ToolButton, Content = searchRow, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(14, 0, 0, 2) };
        searchNav.Click += (_, _) => TorrentSearchWindow.Open();
        _nav.Children.Add(searchNav);
        var h = Ui.Text(L.T("الفئات"), 11.5, Theme.Muted);
        h.Margin = new Thickness(10, 14, 0, 6);
        _nav.Children.Add(h);
        foreach (var c in Settings.Current.Categories) _nav.Children.Add(NavItem("cat:" + c.Name, L.T(c.Name), c.Icon, Theme.Br(c.Color)));
        var queuesHeader = Ui.Text(L.T("قوائم الانتظار"), 11.5, Theme.Muted);
        queuesHeader.Margin = new Thickness(10, 14, 0, 6);
        _nav.Children.Add(queuesHeader);
        foreach (var q in Settings.Current.Queues)
        {
            var queueRow = (FrameworkElement)NavItem("queue:" + q.Name, q.Name, q.IsRunning ? "" : "", q.IsRunning ? Theme.Green : Theme.Muted);
            var menu = new ContextMenu();
            var start = new MenuItem { Header = L.T("بدء القائمة") };
            start.Click += (_, _) => _manager.SetQueueRunning(q.Name, true);
            var stop = new MenuItem { Header = L.T("إيقاف القائمة") };
            stop.Click += (_, _) => _manager.SetQueueRunning(q.Name, false);
            menu.Items.Add(start);
            menu.Items.Add(stop);
            var schedule = new MenuItem { Header = L.T("جدولة…") };
            schedule.Click += (_, _) => ScheduleWindow.Show(this, q.Name);
            menu.Items.Add(schedule);
            queueRow.ContextMenu = menu;
            _nav.Children.Add(queueRow);
        }
        var newQueue = Ui.Button(L.T("قائمة انتظار جديدة"), "", Theme.Button, NewQueue);
        newQueue.Margin = new Thickness(0, 6, 0, 0);
        newQueue.FontSize = 12;
        _nav.Children.Add(newQueue);
        var openRoot = Ui.Button(L.T("فتح مجلد التحميلات"), "", Theme.Button, () => { Directory.CreateDirectory(Settings.Current.DownloadRoot); Ui.Open(Settings.Current.DownloadRoot); });
        openRoot.Margin = new Thickness(0, 16, 0, 0);
        openRoot.FontSize = 12;
        openRoot.Padding = new Thickness(8, 6, 8, 6);
        _nav.Children.Add(openRoot);
        RefreshAd();
    }

    private readonly ContentControl _adHost = new();

    /// <summary>The slide show at the bottom of the side bar: the newest programs and games from IBRA STORE
    /// (the last 10, newest first), then the developer's own ads. It moves on every 4 seconds, stops while the
    /// mouse is on it, and has arrows and dots. Each slide: picture, icon, section, name, short text and a
    /// "View the program" button that opens its page. Nothing to show (no internet, nothing saved) = hidden.</summary>
    private sealed record Slide(string Key, string? Picture, string? Icon, string Section, string Title, string Text, string? Url, string ButtonText, string? AdId);

    /// <summary>The slide show's main color. Empty = the app's own color (it follows the chosen theme);
    /// put a color here (for example "#E0242E") to use that one instead.</summary>
    private const string ACCENT = "";
    private static readonly Brush SlideAccent = ACCENT.Length > 0 ? Theme.Br(ACCENT) : Theme.Gold;
    private static readonly TimeSpan SlideEvery = TimeSpan.FromSeconds(4);

    private List<Slide> _slides = [];
    private int _adIndex;
    private DispatcherTimer? _adTimer;
    private static readonly Dictionary<string, BitmapImage?> SlideImages = [];

    public void RefreshAd()
    {
        var current = _slides.Count > 0 ? _slides[Math.Min(_adIndex, _slides.Count - 1)].Key : null;
        var slides = StoreCenter.Latest.Select(a => new Slide("app:" + a.Slug, a.Background, a.Icon, a.Category, a.Name, a.Tagline, a.PageUrl,
            L.T("عرض البرنامج") + (L.Lang == "ar" ? " ←" : " →"), null)).ToList();
        var ads = MessageFeed.CurrentAds(MessageCenter.Latest.Count > 0 ? MessageCenter.Latest : MessageFeed.Current(MessageFeed.Cached(), L.Lang, DateTime.UtcNow));
        slides.AddRange(ads.Select(m => new Slide("ad:" + m.Id, m.HasImage ? m.Image : null, null,
            m.Kind == "app" ? L.T("برنامج جديد") : L.T("إعلان"), m.Title, m.Text, m.HasLink ? m.Url : null, L.T("فتح"), m.Id)));
        _slides = slides;
        if (_slides.Count == 0) { _adHost.Content = null; _adHost.Visibility = Visibility.Collapsed; return; }
        _adHost.Visibility = Visibility.Visible;
        var keep = _slides.FindIndex(s => s.Key == current);
        _adIndex = keep >= 0 ? keep : 0;
        ShowAd(animate: false);
        if (_adTimer is null)
        {
            _adTimer = new DispatcherTimer { Interval = SlideEvery };
            _adTimer.Tick += (_, _) =>
            {
                if (_slides.Count < 2 || _adHost.IsMouseOver) return; // stays while the mouse is on it
                Step(1);
            };
            _adTimer.Start();
        }
    }

    private void Step(int by)
    {
        if (_slides.Count == 0) return;
        _adIndex = ((_adIndex + by) % _slides.Count + _slides.Count) % _slides.Count;
        ShowAd(animate: true);
        _adTimer?.Stop(); _adTimer?.Start(); // a full 4 seconds after an arrow / dot click
    }

    /// <summary>A picture from a link (or a data: picture), loaded once; null when it can't be read.</summary>
    private static BitmapImage? SlideImage(string? src, int width, Action? loaded)
    {
        if (string.IsNullOrEmpty(src)) return null;
        var key = src + "|" + width;
        if (SlideImages.TryGetValue(key, out var have)) return have;
        BitmapImage? bmp = null;
        try
        {
            bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.DecodePixelWidth = width;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var comma = src.IndexOf(',');
                bmp.StreamSource = new MemoryStream(Convert.FromBase64String(src[(comma + 1)..]));
            }
            else bmp.UriSource = new Uri(src);
            bmp.EndInit();
            if (bmp.IsDownloading)
            {
                bmp.DownloadCompleted += (_, _) => loaded?.Invoke();
                bmp.DownloadFailed += (_, _) => SlideImages[key] = null;
            }
        }
        catch (Exception e) { Log.Write($"slide image: {e.Message}"); bmp = null; }
        SlideImages[key] = bmp;
        return bmp;
    }

    private void ShowAd(bool animate)
    {
        var s = _slides[_adIndex];
        void Go() { if (s.Url is not null) Ui.Open(s.Url); }
        var card = new StackPanel();

        // the picture (first screenshot, or the icon), with the arrows on its sides
        var pic = new Grid { Height = 92 };
        var face = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Background = new LinearGradientBrush(((SolidColorBrush)SlideAccent).Color, Color.FromArgb(0xFF, 0x18, 0x18, 0x1C), 35) };
        var picture = new Border { CornerRadius = new CornerRadius(8) };
        void Paint(BitmapImage? b) { if (b is not null && !b.IsDownloading) picture.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; }
        BitmapImage? bg = null;
        bg = SlideImage(s.Picture, 360, () => Dispatcher.Invoke(() => Paint(bg)));
        Paint(bg);
        face.Child = picture;
        pic.Children.Add(face);
        if (s.AdId is not null)
        {
            var close = Ui.Button("", "", Theme.ToolButton, () => { MessageFeed.CloseAd(s.AdId); RefreshAd(); });
            close.Padding = new Thickness(3);
            close.ToolTip = L.T("إخفاء");
            close.Background = Theme.Card;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Top;
            close.Margin = new Thickness(0, 4, 4, 0);
            pic.Children.Add(close);
        }
        if (_slides.Count > 1)
        {
            Button Arrow(string glyph, int by, HorizontalAlignment side)
            {
                var b = Ui.Button("", null, Theme.ToolButton, () => Step(by));
                b.Content = Ui.Glyph(glyph, 12, Theme.Ink);
                b.Padding = new Thickness(2, 6, 2, 6);
                b.Background = Theme.Card;
                b.Opacity = 0.85;
                b.HorizontalAlignment = side;
                b.VerticalAlignment = VerticalAlignment.Center;
                b.Margin = new Thickness(3, 0, 3, 0);
                b.ToolTip = by < 0 ? L.T("السابق") : L.T("التالي");
                return b;
            }
            pic.Children.Add(Arrow("", -1, HorizontalAlignment.Left));
            pic.Children.Add(Arrow("", 1, HorizontalAlignment.Right));
        }
        card.Children.Add(pic);

        // icon + section
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        if (SlideImage(s.Icon, 72, null) is { } iconBmp)
        {
            var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 6, 0),
                Background = new ImageBrush(iconBmp) { Stretch = Stretch.UniformToFill }, BorderBrush = Theme.Line, BorderThickness = new Thickness(1) };
            if (iconBmp.IsDownloading) { icon.Visibility = Visibility.Collapsed; iconBmp.DownloadCompleted += (_, _) => icon.Visibility = Visibility.Visible; }
            row.Children.Add(icon);
        }
        if (s.Section.Length > 0)
        {
            var chip = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(0x26, ((SolidColorBrush)SlideAccent).Color.R, ((SolidColorBrush)SlideAccent).Color.G, ((SolidColorBrush)SlideAccent).Color.B)),
                Child = Ui.Text(s.Section, 10.5, SlideAccent, bold: true) };
            ((TextBlock)chip.Child).TextTrimming = TextTrimming.CharacterEllipsis;
            chip.MaxWidth = 110;
            row.Children.Add(chip);
        }
        if (row.Children.Count > 0) card.Children.Add(row);

        // name and short text
        var title = Ui.Text(s.Title, 13, Theme.Ink, bold: true, wrap: TextWrapping.Wrap);
        title.Margin = new Thickness(0, 6, 0, 0);
        title.MaxHeight = 38;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        card.Children.Add(title);
        if (s.Text.Length > 0)
        {
            var body = Ui.Text(s.Text, 11.5, Theme.Muted, wrap: TextWrapping.Wrap);
            body.Margin = new Thickness(0, 3, 0, 0);
            body.MaxHeight = 32; // two lines
            body.TextTrimming = TextTrimming.CharacterEllipsis;
            card.Children.Add(body);
        }
        if (s.Url is not null)
        {
            var open = Ui.Button("", null, Theme.PrimaryButton, Go);
            var label = Ui.Text(s.ButtonText, 12, null, bold: true);
            label.TextAlignment = TextAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground") { Source = open });
            open.Content = label;
            if (ACCENT.Length > 0) { open.Background = SlideAccent; open.BorderBrush = SlideAccent; }
            open.Margin = new Thickness(0, 8, 0, 0);
            open.FontSize = 12;
            open.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.Children.Add(open);
        }

        // dots: which slide this is (a click shows that one)
        if (_slides.Count > 1)
        {
            var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            for (var k = 0; k < _slides.Count; k++)
            {
                var n = k;
                var dot = new Border { Width = k == _adIndex ? 12 : 5, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(1.5, 0, 1.5, 0),
                    Background = k == _adIndex ? SlideAccent : Theme.Line, Cursor = Cursors.Hand, ToolTip = _slides[k].Title };
                dot.MouseLeftButtonUp += (_, e) => { e.Handled = true; _adIndex = n; Step(0); };
                dots.Children.Add(dot);
            }
            card.Children.Add(dots);
        }

        var box = Ui.Card(card, new Thickness(8));
        box.BorderBrush = SlideAccent;
        if (s.Url is not null)
        {
            // the picture, the name and the text open the page too
            box.Cursor = Cursors.Hand;
            box.ToolTip = s.Title;
            box.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject d && FindButton(d)) return;
                if (e.Handled) return;
                Go();
            };
        }
        _adHost.Content = box;
        if (animate)
        {
            box.Opacity = 0;
            box.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)));
        }
    }

    /// <summary>True when the click was on a button inside the card (the close / open buttons handle their own clicks).</summary>
    private static bool FindButton(DependencyObject d)
    {
        for (var x = d; x is not null; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is System.Windows.Controls.Primitives.ButtonBase) return true;
        return false;
    }

    private UIElement NavItem(string key, string text, string glyph, Brush color)
    {
        var row = new DockPanel();
        var g = Ui.Glyph(glyph, 14, color);
        g.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(g, Dock.Left);
        row.Children.Add(g);
        var count = Ui.Text("", 11.5, Theme.Muted);
        DockPanel.SetDock(count, Dock.Right);
        row.Children.Add(count);
        row.Children.Add(Ui.Text(text, 13));
        _counts[key] = count;
        var rb = new RadioButton { Style = Theme.Nav, Content = row, Tag = key, GroupName = "nav", IsChecked = key == _filter, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        rb.Checked += (_, _) => { _filter = key; _view.Refresh(); UpdateEmpty(); };
        return rb;
    }

    private void BuildList()
    {
        _list.Background = Theme.Bg;
        _list.Foreground = Theme.Ink;
        _list.FlowDirection = FlowDirection.LeftToRight;
        _list.BorderThickness = new Thickness(0);
        _list.ItemContainerStyle = Theme.Row;
        _list.ItemsSource = _view;
        _list.SelectionMode = SelectionMode.Extended;
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
        var grid = new GridView { ColumnHeaderContainerStyle = Theme.Header, AllowsColumnReorder = false };

        // name with its type icon
        var name = new FrameworkElementFactory(typeof(DockPanel));
        var icon = new FrameworkElementFactory(typeof(TextBlock));
        icon.SetValue(TextBlock.FontFamilyProperty, Theme.Icons);
        icon.SetValue(TextBlock.FontSizeProperty, 16.0);
        icon.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 10, 0));
        icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        icon.SetValue(DockPanel.DockProperty, Dock.Left);
        icon.SetBinding(TextBlock.TextProperty, new Binding(nameof(Row.Glyph)));
        icon.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Row.GlyphBrush)));
        name.AppendChild(icon);
        var nameText = TextCell(nameof(Row.Name), null, 13.5);
        nameText.SetBinding(FrameworkElement.FlowDirectionProperty, new Binding(nameof(Row.NameFlow)));
        nameText.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        name.AppendChild(nameText);
        grid.Columns.Add(Column(L.T("اسم الملف"), 300, name, "name"));
        grid.Columns.Add(Column(L.T("الفئة"), 78, TextCell(nameof(Row.Category), Theme.Muted, 12), "category"));
        grid.Columns.Add(Column(L.T("الحجم"), 88, TextCell(nameof(Row.Size), ltr: true), "size"));
        // state: "61.3%  جاري التحميل" with a thin bar under it
        var status = new FrameworkElementFactory(typeof(StackPanel));
        status.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        status.AppendChild(TextCell(nameof(Row.Status), null, 12, nameof(Row.StatusBrush)));
        var bar = new FrameworkElementFactory(typeof(ProgressBar));
        bar.SetValue(FrameworkElement.StyleProperty, Theme.Progress);
        bar.SetValue(FrameworkElement.HeightProperty, 4.0);
        bar.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 3, 6, 0));
        bar.SetValue(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, 100.0);
        bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding(nameof(Row.Percent)) { Mode = BindingMode.OneWay });
        bar.SetBinding(Control.ForegroundProperty, new Binding(nameof(Row.BarBrush)));
        bar.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(Row.BarVisible)));
        status.AppendChild(bar);
        grid.Columns.Add(Column(L.T("الحالة"), 150, status, "status"));
        grid.Columns.Add(Column(L.T("الوقت المتبقي"), 110, TextCell(nameof(Row.Eta), ltr: true), "eta"));
        grid.Columns.Add(Column(L.T("معدل النقل"), 94, TextCell(nameof(Row.Speed), Theme.Gold, ltr: true), "speed"));
        // buttons on each row: pause / resume, open folder (finished), delete
        var actions = new FrameworkElementFactory(typeof(StackPanel));
        actions.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        actions.AppendChild(RowButton("\uE769", L.T("إيقاف"), nameof(Row.PauseVisible), Theme.Ink, r => _manager.Pause(r.Item)));
        actions.AppendChild(RowButton("\uE768", L.T("استئناف"), nameof(Row.ResumeVisible), Theme.Green, r => _manager.Resume(r.Item)));
        actions.AppendChild(RowButton("\uE838", L.T("فتح المجلد"), nameof(Row.FolderVisible), Theme.Ink, r => Ui.ShowInFolder(r.Item.FullPath)));
        actions.AppendChild(RowButton("\uE711", L.T("حذف"), null, Theme.Red, r => { _list.SelectedItem = r; Delete(); }));
        grid.Columns.Add(new GridViewColumn { Header = new GridViewColumnHeader { Content = "", IsHitTestVisible = false }, Width = 100, CellTemplate = new DataTemplate { VisualTree = actions } });
        grid.Columns.Add(Column(L.T("آخر تاريخ"), 120, TextCell(nameof(Row.Date), Theme.Muted, 12, ltr: true), "date"));
        grid.Columns.Add(Column(L.T("الوصف"), 120, TextCell(nameof(Row.Description), Theme.Muted, 12), "description"));
        _list.View = grid;

        _list.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(_list, d) is ListViewItem { DataContext: Row r })
            {
                if (r.Item.Status == DownloadStatus.Completed) OpenFile(r.Item);
                else ProgressWindow.Open(r.Item, _manager);
            }
        };
        _list.SelectionChanged += (_, _) => UpdateDetail();

        // Finished files can be dragged out to the desktop or any folder (moved on the same drive, copied to another).
        ListViewItem? pressedSelected = null;
        FileDrag.Attach(_list, Selected, () => pressedSelected = null, e =>
        {
            pressedSelected = null;
            if (e.OriginalSource is not DependencyObject d) return false;
            for (var p = d; p is not null && p != _list; p = p is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
                if (p is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.ScrollBar or GridViewColumnHeader) return false;
            if (ItemsControl.ContainerFromElement(_list, d) is not ListViewItem item) return false;
            // pressing on one of several selected rows keeps them all selected, so all of them can be dragged together
            if (item.IsSelected && _list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
            {
                pressedSelected = item;
                e.Handled = true;
            }
            return true;
        });
        _list.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (pressedSelected is { DataContext: Row r }) _list.SelectedItem = r; // a plain click: only that row
            pressedSelected = null;
        };
        var menu = new ContextMenu { FlowDirection = FlowDirection.LeftToRight };
        _list.ContextMenu = menu;
        _list.ContextMenuOpening += (_, e) => { if (Selected().Count == 0) e.Handled = true; else FillMenu(menu); };
    }

    /// <summary>A small square icon button in a list row; <paramref name="visibleWhen"/> names a Row property.</summary>
    private FrameworkElementFactory RowButton(string glyph, string tip, string? visibleWhen, Brush color, Action<Row> act)
    {
        var b = new FrameworkElementFactory(typeof(Button));
        b.SetValue(FrameworkElement.StyleProperty, Theme.Button);
        b.SetValue(Control.PaddingProperty, new Thickness(0));
        b.SetValue(FrameworkElement.WidthProperty, 28.0);
        b.SetValue(FrameworkElement.HeightProperty, 26.0);
        b.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
        b.SetValue(FrameworkElement.ToolTipProperty, tip);
        if (visibleWhen is not null) b.SetBinding(UIElement.VisibilityProperty, new Binding(visibleWhen));
        var g = new FrameworkElementFactory(typeof(TextBlock));
        g.SetValue(TextBlock.TextProperty, glyph);
        g.SetValue(TextBlock.FontFamilyProperty, Theme.Icons);
        g.SetValue(TextBlock.FontSizeProperty, 12.0);
        g.SetValue(TextBlock.ForegroundProperty, color);
        g.SetValue(FrameworkElement.FlowDirectionProperty, FlowDirection.LeftToRight);
        b.AppendChild(g);
        b.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
        {
            e.Handled = true;
            if (s is FrameworkElement { DataContext: Row r }) { act(r); Sync(); }
        }));
        return b;
    }

    private GridViewColumn Column(string header, double width, FrameworkElementFactory cell, string sortKey)
    {
        var h = new GridViewColumnHeader { Content = header, Tag = sortKey };
        h.Click += (_, _) =>
        {
            _sortDesc = _sortBy == sortKey ? !_sortDesc : sortKey is "date" or "size";
            _sortBy = sortKey;
            Resort();
        };
        return new GridViewColumn { Header = h, Width = width, CellTemplate = new DataTemplate { VisualTree = cell } };
    }

    private static FrameworkElementFactory TextCell(string path, Brush? fg = null, double size = 13, string? brushPath = null, bool ltr = false)
    {
        var t = new FrameworkElementFactory(typeof(TextBlock));
        if (ltr)
        {
            t.SetValue(FrameworkElement.FlowDirectionProperty, FlowDirection.LeftToRight);
            t.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        }
        t.SetBinding(TextBlock.TextProperty, new Binding(path) { Mode = BindingMode.OneWay });
        t.SetValue(TextBlock.FontSizeProperty, size);
        t.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        t.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        if (brushPath is not null) t.SetBinding(TextBlock.ForegroundProperty, new Binding(brushPath));
        else if (fg is not null) t.SetValue(TextBlock.ForegroundProperty, fg);
        t.SetBinding(FrameworkElement.ToolTipProperty, new Binding(path) { Mode = BindingMode.OneWay });
        return t;
    }

    /// <summary>The right-click menu on a download (like IDM): open, folder, pause/resume, the links it came from,
    /// rename, move to a queue, delete, properties.</summary>
    private void FillMenu(ContextMenu m)
    {
        m.Items.Clear();
        MenuItem Add(string text, string glyph, Action a, bool enabled = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = enabled };
            mi.Icon = Ui.Glyph(glyph, 13, Theme.Muted);
            mi.Click += (_, _) => a();
            m.Items.Add(mi);
            return mi;
        }
        void Sep() => m.Items.Add(new Separator());
        var sel = Selected();
        var one = sel.FirstOrDefault();
        if (one is null) return;
        var done = one.Status == DownloadStatus.Completed;
        var exists = done && File.Exists(one.FullPath);

        if (done) Add(L.T("فتح"), "\uE8E5", OpenSelectedFile, exists);
        if (done) Add(L.T("فتح باستخدام…"), "\uE7AC", () => OpenWith(one.FullPath), exists);
        Add(L.T("فتح المجلد"), "\uE838", OpenSelectedFolder);
        if (!done) Add(L.T("عرض نافذة التقدّم"), "\uE9D9", () => ProgressWindow.Open(one, _manager));
        if (sel.Count == 1 && one.Kind == DownloadKind.Torrent) Add(L.T("اختيار الملفات…"), "\uE762", () => TorrentWindow.Edit(one));
        Sep();
        if (sel.Any(i => i.Status is DownloadStatus.Paused or DownloadStatus.Error or DownloadStatus.Queued))
            Add(L.T("استئناف"), "\uE768", () => ForSelected(i => _manager.Resume(i)));
        if (sel.Any(i => i.IsActive || i.Status == DownloadStatus.Queued))
            Add(L.T("إيقاف"), "\uE769", () => ForSelected(i => _manager.Pause(i)));
        if (sel.Any(i => i.Seeding))
            Add(L.T("إيقاف المشاركة"), "\uE71A", () => { foreach (var i in sel.Where(i => i.Seeding)) _ = Torrents.StopAsync(i, forget: false); Sync(); });
        Add(L.T("إعادة التحميل من البداية"), "\uE72C", () => ForSelected(i => _manager.Redownload(i)));
        m.Items.Add(QueueTargets(L.T("نقل إلى قائمة")));
        Sep();
        Add(L.T("نسخ رابط التحميل"), "\uE71B", () => CopyText(string.Join(Environment.NewLine, sel.Select(i => i.Url))));
        var page = one.PageUrl ?? one.Request?.Referrer;
        if (!string.IsNullOrEmpty(page) && page != one.Url)
            Add(L.T("نسخ رابط الصفحة"), "\uE71B", () => CopyText(page));
        Add(L.T("فتح صفحة التحميل بالمتصفح"), "\uE774", () => Ui.Open(string.IsNullOrEmpty(page) ? one.Url : page));
        Add(L.T("نسخ مسار الملف"), "\uE8C8", () => CopyText(string.Join(Environment.NewLine, sel.Select(i => i.FullPath))));
        if (sel.Count == 1 && !_manager.IsRunning(one)) Add(L.T("إعادة تسمية…"), "\uE8AC", () => Rename(one));
        Sep();
        Add(L.T("حذف…"), "\uE74D", Delete);
        Sep();
        if (sel.Count == 1) Add(L.T("خصائص"), "\uE946", () => PropertiesWindow.Show(this, one));
    }

    private static void CopyText(string text)
    {
        try { Clipboard.SetText(text); } catch (Exception) { }
    }

    private static void OpenWith(string file)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {file}") { UseShellExecute = false }); }
        catch (Exception e) { Log.Write($"open with: {e.Message}"); }
    }

    /// <summary>Renames the file on disk and in the list (for a download that is not running).</summary>
    private void Rename(DownloadItem item)
    {
        var name = Ui.AskText(this, L.T("إعادة تسمية"), L.T("الاسم الجديد للملف"), item.FileName);
        if (string.IsNullOrWhiteSpace(name)) return;
        name = FileNames.Clean(name.Trim());
        if (name == item.FileName) return;
        var target = Path.Combine(item.Folder, name);
        if (File.Exists(target)) { Ui.Message(this, L.T("إعادة تسمية"), L.T("يوجد ملف بنفس الاسم في هذا المجلد.")); return; }
        try
        {
            if (File.Exists(item.FullPath)) File.Move(item.FullPath, target);
            else if (File.Exists(item.PartPath)) File.Move(item.PartPath, target + ".ibdmpart");
            item.FileName = name;
            _manager.Save();
            Sync();
        }
        catch (Exception e) { Ui.Message(this, L.T("إعادة تسمية"), e.Message); }
    }

    // ---------- keeping the list current ----------

    /// <summary>Shows and selects one download in the list (used by "into the app" in the progress window).</summary>
    public void Select(DownloadItem item)
    {
        // a torrent is shown in «التورنت», an ordinary download in the other sections
        if ((item.Kind == DownloadKind.Torrent) != (_filter == "torrent")) SetFilter(item.Kind == DownloadKind.Torrent ? "torrent" : "all");
        Sync();
        var row = _rows.FirstOrDefault(r => r.Item == item);
        if (row is null) return;
        _list.SelectedItem = row;
        _list.ScrollIntoView(row);
        _list.Focus();
    }

    public void Sync()
    {
        var items = _manager.Items;
        var ids = items.Select(i => i.Id).ToHashSet();
        for (var i = _rows.Count - 1; i >= 0; i--) if (!ids.Contains(_rows[i].Item.Id)) _rows.RemoveAt(i);
        var have = _rows.Select(r => r.Item.Id).ToHashSet();
        var added = false;
        foreach (var item in items.Where(i => !have.Contains(i.Id)).Reverse()) { _rows.Insert(0, new Row(item)); added = true; }
        foreach (var r in _rows) r.Refresh();
        if (added) Resort();

        var torrents = items.Count(i => i.Kind == DownloadKind.Torrent);
        Count("torrent", torrents);
        var plain = items.Where(i => i.Kind != DownloadKind.Torrent).ToList(); // the other sections count ordinary downloads only
        Count("all", plain.Count);
        Count("active", plain.Count(i => i.IsActive || i.Status == DownloadStatus.Queued));
        Count("unfinished", plain.Count(i => i.Status != DownloadStatus.Completed));
        Count("done", plain.Count(i => i.Status == DownloadStatus.Completed));
        foreach (var c in Settings.Current.Categories) Count("cat:" + c.Name, plain.Count(i => i.Category == c.Name));
        foreach (var q in Settings.Current.Queues) Count("queue:" + q.Name, plain.Count(i => i.QueueName == q.Name));

        var speed = _manager.TotalSpeed;
        var active = items.Count(i => i.IsActive);
        _speed.Text = active > 0 ? L.F("⬇ {0} قيد التحميل", active) : "";
        _speedValue.Text = active > 0 ? Fmt.Speed(speed) : "";
        var progressItem = items.FirstOrDefault(i => i.Status == DownloadStatus.Downloading && i.TotalBytes > 0);
        var trayText = active > 0
            ? Program.ProductName + " — " + L.T("يوجد تحميل جارٍ") + (progressItem is null ? "" : $" {progressItem.Percent:0}%")
            : Program.ProductName;
        IbdmApp.Instance.Tray?.SetTooltip(trayText);
        Title = active > 0 && items.FirstOrDefault(i => i.Status == DownloadStatus.Downloading) is { TotalBytes: > 0 } a
            ? $"{a.Percent:0}% — {Program.ProductName} {Program.Version}" : $"{Program.ProductName} {Program.Version}";

        var server = IbdmApp.Instance.Server;
        if (server is null) { _extStatus.Text = L.T("خادم الإضافة متوقف"); _extDot.Foreground = Theme.Red; }
        else if ((DateTime.Now - server.LastExtensionContact).TotalMinutes < 3) { _extStatus.Text = L.T("إضافة المتصفح متصلة"); _extDot.Foreground = Theme.Green; }
        else { _extStatus.Text = L.T("إضافة المتصفح غير متصلة — اضغط لتثبيتها"); _extDot.Foreground = Theme.Muted; }

        UpdateEmpty();
        UpdateDetail();
    }

    private void Count(string key, int n)
    {
        if (_counts.TryGetValue(key, out var t)) t.Text = n > 0 ? n.ToString() : "";
    }

    private void UpdateEmpty() => _empty.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateDetail()
    {
        var sel = Selected();
        if (sel.Count != 1) { _detail.Text = sel.Count > 1 ? L.F("تم تحديد {0} تحميلات", sel.Count) : Program.ProductName; return; }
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
        var q = _search.Text.Trim();
        return ok && (q.Length == 0 || i.FileName.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Url.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    private void Resort()
    {
        _view.SortDescriptions.Clear();
        var prop = _sortBy switch
        {
            "name" => "Item.FileName",
            "category" => "Item.Category",
            "size" => "Item.TotalBytes",
            "description" => "Item.Description",
            "progress" => "Percent",
            "speed" => "Item.Speed",
            "status" => "Item.Status",
            _ => "Item.Added",
        };
        _view.SortDescriptions.Add(new SortDescription(prop, _sortDesc ? ListSortDirection.Descending : ListSortDirection.Ascending));
    }

    // ---------- actions ----------

    private List<DownloadItem> Selected() => _list.SelectedItems.Cast<Row>().Select(r => r.Item).ToList();

    private void ForSelected(Action<DownloadItem> a)
    {
        var sel = Selected();
        if (sel.Count == 0) { Ui.Message(this, L.T("لم يتم تحديد تحميل"), L.T("اختر تحميلاً من القائمة أولاً.")); return; }
        foreach (var i in sel) a(i);
        Sync();
    }

    public void AddUrl()
    {
        var url = AddUrlDialog.Ask(this);
        if (url is null) return;
        if (Torrents.IsMagnet(url)) { TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = url }); return; }
        if (url.Contains("/playlist?", StringComparison.OrdinalIgnoreCase) && YtDlp.IsPlaylistUrl(url)) { BatchWindow.ShowPlaylist(this, _manager, url); return; }
        if (Pinterest.IsBoardLink(url)) { PinterestWindow.Show(this, _manager, url); return; }
        Capture.Handle(new CaptureRequest { Kind = "link", Url = url, QueueName = CurrentQueueName() });
    }

    /// <summary>"Download video": a page link (YouTube, Instagram…) or a file link; the link is searched for videos
    /// and every available quality is listed, a plain file link is downloaded as a file.</summary>
    public void AddVideo()
    {
        var url = AddUrlDialog.Ask(this, video: true);
        if (url is null) return;
        if (url.Contains("/playlist?", StringComparison.OrdinalIgnoreCase) && YtDlp.IsPlaylistUrl(url)) { BatchWindow.ShowPlaylist(this, _manager, url); return; }
        if (Pinterest.IsBoardLink(url)) { PinterestWindow.Show(this, _manager, url); return; }
        Capture.Handle(new CaptureRequest { Kind = "media", Url = url, PageUrl = url, QueueName = CurrentQueueName() });
    }

    private string CurrentQueueName() => _filter.StartsWith("queue:") ? _filter[6..] : Settings.Current.Queues.FirstOrDefault(q => q.IsRunning)?.Name ?? Settings.DefaultQueueName;

    private void NewQueue() => CreateQueue();

    /// <summary>Asks for a name and creates the queue; returns its name (null when cancelled).</summary>
    private string? CreateQueue()
    {
        string? created = null;
        var w = new Window { Title = L.T("قائمة انتظار جديدة"), Width = 380, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this };
        Ui.Setup(w, L.T("قائمة انتظار جديدة"), 380, 150);
        var input = Ui.Input();
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Ui.Label(L.T("اسم القائمة")));
        root.Children.Add(input);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        var save = Ui.Button(L.T("إنشاء"), "", Theme.PrimaryButton, () => { if (!string.IsNullOrWhiteSpace(input.Text)) { created = input.Text.Trim(); _manager.CreateQueue(created); w.Close(); } });
        save.IsDefault = true;
        var cancel = Ui.Button(L.T("إلغاء"), style: Theme.Button, click: w.Close);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(save);
        actions.Children.Add(cancel);
        root.Children.Add(actions);
        w.Content = root;
        w.Loaded += (_, _) => input.Focus();
        w.ShowDialog();
        return created is null ? null : Settings.Current.Queues.FirstOrDefault(q => string.Equals(q.Name, created, StringComparison.OrdinalIgnoreCase))?.Name ?? created;
    }

    public void OpenSettings()
    {
        var w = new SettingsWindow(_manager) { Owner = this };
        w.ShowDialog();
    }

    private void OpenSelectedFile()
    {
        var i = Selected().FirstOrDefault();
        if (i is null) return;
        if (i.Status != DownloadStatus.Completed) { Ui.Message(this, L.T("الملف غير مكتمل"), L.T("انتظر حتى يكتمل التحميل.")); return; }
        OpenFile(i);
    }

    private void OpenFile(DownloadItem i)
    {
        if (File.Exists(i.FullPath)) Ui.Open(i.FullPath);
        else Ui.Message(this, L.T("الملف غير موجود"), L.F("ربما تم نقله أو حذفه:\n{0}", i.FullPath));
    }

    private void OpenSelectedFolder()
    {
        var i = Selected().FirstOrDefault();
        if (i is null) { Directory.CreateDirectory(Settings.Current.DownloadRoot); Ui.Open(Settings.Current.DownloadRoot); return; }
        if (i.Status == DownloadStatus.Completed) Ui.ShowInFolder(i.FullPath);
        else { Directory.CreateDirectory(i.Folder); Ui.Open(i.Folder); }
    }

    private async void Delete()
    {
        var sel = Selected();
        if (sel.Count == 0) return;
        var what = sel.Count == 1 ? $"«{sel[0].FileName}»" : L.F("{0} تحميلات", sel.Count);
        var anyDone = sel.Any(i => i.Status == DownloadStatus.Completed);
        var choice = anyDone
            ? Ui.Ask(this, L.T("حذف"), L.F("هل تريد حذف {0} من القائمة؟", what), L.T("حذف من القائمة فقط"), L.T("حذف مع الملف من الجهاز"), L.T("إلغاء"))
            : Ui.Ask(this, L.T("حذف"), L.F("هل تريد حذف {0}؟ سيتم حذف الجزء غير المكتمل.", what), L.T("حذف"), L.T("إلغاء")) switch { 0 => 0, _ => 2 };
        if (choice is < 0 or 2) return;
        foreach (var i in sel) await _manager.RemoveAsync(i, deleteFile: choice == 1);
        Sync();
    }

    /// <summary>Clears every finished download from the list (the files stay on the computer unless asked).</summary>
    private async void DeleteCompleted()
    {
        var done = _manager.Items.Where(i => i.Status == DownloadStatus.Completed).ToList();
        if (done.Count == 0) { Ui.Message(this, L.T("حذف المكتملة"), L.T("لا توجد تحميلات مكتملة في القائمة.")); return; }
        var choice = Ui.Ask(this, L.T("حذف المكتملة"), L.F("هل تريد حذف {0} من القائمة؟", L.F("{0} تحميلات مكتملة", done.Count)),
            L.T("حذف من القائمة فقط"), L.T("حذف مع الملف من الجهاز"), L.T("إلغاء"));
        if (choice is < 0 or 2) return;
        foreach (var i in done) await _manager.RemoveAsync(i, deleteFile: choice == 1);
        Sync();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && _search.IsKeyboardFocused == false) { Delete(); e.Handled = true; }
        else if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { AddUrl(); e.Handled = true; }
        else if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && !_search.IsKeyboardFocused)
        {
            var text = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
            if (BatchWindow.Links(text).Count > 1) { BatchWindow.ShowLinks(this, _manager, string.Join(Environment.NewLine, BatchWindow.Links(text))); e.Handled = true; return; }
            if (Pinterest.IsBoardLink(text)) { PinterestWindow.Show(this, _manager, text); e.Handled = true; return; }
            if (Torrents.IsMagnet(text)) { TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = text }); e.Handled = true; return; }
            if (Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http"))
            {
                Capture.Handle(new CaptureRequest { Kind = "link", Url = text });
                e.Handled = true;
            }
        }
        else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control && !_search.IsKeyboardFocused) { _list.SelectAll(); e.Handled = true; }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (IbdmApp.Instance.Quitting) return;
        if (Settings.Current.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            if (!Settings.Current.HasSeenTrayHint)
            {
                Settings.Current.HasSeenTrayHint = true;
                Settings.Current.Save();
                IbdmApp.Instance.Tray?.Notify(L.T("IBDM Pro يعمل في الخلفية"), L.T("البرنامج بجانب الساعة حتى يلتقط التحميلات من المتصفح. للخروج: زر يمين على الأيقونة ← خروج."), null);
            }
        }
        else
        {
            e.Cancel = true;
            IbdmApp.Instance.Quit();
        }
    }
}


