using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace IbdmPro.Mac;

/// <summary>The window each download gets while it runs (like IDM): file details, how far it has got, speed,
/// time left, each connection's range and progress, and what to do when it finishes.</summary>
public sealed class ProgressWindow : Window
{
    private static readonly Dictionary<string, ProgressWindow> OpenWindows = [];

    private readonly DownloadItem _item;
    private readonly DownloadManager _manager;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _finishedHandled;

    private readonly PathIcon _icon = new() { Width = 24, Height = 24 };
    private readonly Border _iconTile = new() { Width = 48, Height = 48, CornerRadius = new CornerRadius(12) };
    private readonly TextBlock _name = Look.Text("", 15, Look.Ink, bold: true);
    private readonly TextBlock _url = Look.Ltr("", 11.5, Look.Muted);
    private readonly TextBlock _status = Look.Text("", 13, Look.Gold, bold: true);
    private readonly TextBlock _size = Look.Ltr("", 13, Look.Ink, bold: true);
    private readonly TextBlock _done = Look.Ltr("", 13, Look.Ink);
    private readonly TextBlock _speed = Look.Ltr("", 13, Look.Gold, bold: true);
    private readonly TextBlock _eta = Look.Ltr("", 13, Look.Ink);
    private readonly TextBlock _resume = Look.Text("", 13, Look.Ink);
    private readonly TextBlock _conns = Look.Ltr("", 13, Look.Ink);
    private readonly ProgressBar _bar = new() { Maximum = 100, Height = 14, MinHeight = 14, Background = Look.Line };
    private readonly TextBlock _percent = Look.Ltr("", 22, Look.Ink, bold: true);
    private readonly SegmentBar _segments = new();
    private readonly StackPanel _connRows = new();
    private readonly StackPanel _details = new();
    private readonly Button _pause, _cancel, _toggleDetails, _toApp;
    private readonly WrapPanel _runningButtons = new();
    private readonly WrapPanel _doneButtons = new() { IsVisible = false };
    private readonly CheckBox _autoClose, _openFile, _openFolder, _dontShow;
    private readonly TextBlock _error = Look.Text("", 12.5, Look.Red, wrap: true);

    public static void Open(DownloadItem item, DownloadManager manager, bool activate = true)
    {
        if (OpenWindows.TryGetValue(item.Id, out var w))
        {
            if (activate) w.Activate();
            return;
        }
        w = new ProgressWindow(item, manager);
        OpenWindows[item.Id] = w;
        // A small file can finish (and its window close itself) before the window is shown: never an error box.
        try
        {
            w.Show();
            if (activate) w.Activate();
        }
        catch (InvalidOperationException) { OpenWindows.Remove(item.Id); }
    }

    /// <summary>For the build's snapshots.</summary>
    public static Window Preview(DownloadItem item, DownloadManager manager) => new ProgressWindow(item, manager);

    public static bool IsOpenFor(DownloadItem item) => OpenWindows.ContainsKey(item.Id);

    public static void CloseFor(DownloadItem item)
    {
        if (OpenWindows.TryGetValue(item.Id, out var w)) w.Close();
    }

    private ProgressWindow(DownloadItem item, DownloadManager manager)
    {
        _item = item;
        _manager = manager;
        Look.Setup(this, item.FileName, 700, 600);
        MinWidth = 540;
        MinHeight = 400;
        var s = Settings.Current;

        // header
        _iconTile.Child = _icon;
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(_iconTile, Dock.Left);
        head.Children.Add(_iconTile);
        var titles = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _name.HorizontalAlignment = HorizontalAlignment.Left;
        titles.Children.Add(_name);
        titles.Children.Add(_url);
        head.Children.Add(titles);

        // facts
        var facts = new Grid { Margin = new Thickness(0, 4, 0, 0), ColumnDefinitions = ColumnDefinitions.Parse("128,*") };
        var rows = new (string, Control)[]
        {
            (L.T("الحالة"), _status), (L.T("حجم الملف"), _size), (L.T("المحمَّل"), _done), (L.T("معدل النقل"), _speed),
            (L.T("الوقت المتبقي"), _eta), (L.T("إمكانية الاستئناف"), _resume), (L.T("الاتصالات"), _conns),
        };
        for (var i = 0; i < rows.Length; i++)
        {
            facts.RowDefinitions.Add(new RowDefinition { Height = new GridLength(23) });
            var l = Look.Text(rows[i].Item1, 12, Look.Muted);
            Grid.SetRow(l, i);
            facts.Children.Add(l);
            var v = rows[i].Item2;
            if (v is TextBlock { FlowDirection: FlowDirection.LeftToRight } tb) tb.TextAlignment = TextAlignment.Right;
            Grid.SetRow(v, i);
            Grid.SetColumn(v, 1);
            facts.Children.Add(v);
        }
        var factsCard = Look.CardBox(facts, 10);

        // big progress
        var progress = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        _percent.Margin = new Thickness(8, 0, 0, 0);
        _percent.MinWidth = 64;
        _percent.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(_percent, Dock.Right);
        progress.Children.Add(_percent);
        _bar.VerticalAlignment = VerticalAlignment.Center;
        progress.Children.Add(_bar);

        // buttons
        _pause = Look.Button(L.T("إيقاف مؤقت"), Look.Icons.Pause, click: TogglePause);
        _cancel = Look.Button(L.T("إلغاء التحميل"), Look.Icons.Close, click: Cancel);
        _toggleDetails = Look.Button(L.T("إخفاء التفاصيل"), Look.Icons.List, click: ToggleDetails);
        _toApp = Look.Button(L.T("للبرنامج"), Look.Icons.Download, click: SendToApp);
        ToolTip.SetTip(_toApp, L.T("إغلاق هذه النافذة ومتابعة التحميل داخل نافذة البرنامج"));
        foreach (var b in new[] { _pause, _cancel, _toggleDetails, _toApp }) { b.Margin = new Thickness(0, 0, 8, 0); _runningButtons.Children.Add(b); }

        var openFile = Look.Button(L.T("فتح الملف"), Look.Icons.File, true, () => { OpenFileNow(); Close(); });
        var openFolder = Look.Button(L.T("فتح المجلد"), Look.Icons.Folder, click: () => { Look.ShowInFinder(_item.FullPath); Close(); });
        var close = Look.Button(L.T("إغلاق"), click: Close);
        foreach (var b in new[] { openFile, openFolder, close }) { b.Margin = new Thickness(0, 0, 8, 0); _doneButtons.Children.Add(b); }
        var buttonRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        buttonRow.Children.Add(_runningButtons);
        buttonRow.Children.Add(_doneButtons);

        // per-connection details
        _details.Margin = new Thickness(0, 8, 0, 0);
        _details.Children.Add(Look.Text(L.T("نقاط البداية لكل اتصال وحالة تقدّمه"), 12, Look.Muted));
        _segments.Margin = new Thickness(0, 4, 0, 6);
        _details.Children.Add(_segments);
        var listHead = ConnRow("N.", L.T("المحمَّل"), L.T("المعلومات"), header: true);
        var list = new StackPanel();
        list.Children.Add(listHead);
        list.Children.Add(new ScrollViewer { Content = _connRows, MaxHeight = 100 });
        _details.Children.Add(Look.CardBox(list, 4));

        // when it finishes
        _autoClose = Look.Check(L.T("إغلاق هذه النافذة تلقائياً بعد انتهاء التحميل"), s.ProgressAutoClose);
        _openFile = Look.Check(L.T("فتح الملف بعد انتهاء التحميل"), s.ProgressOpenFile);
        _openFolder = Look.Check(L.T("فتح المجلد بعد انتهاء التحميل"), s.ProgressOpenFolder);
        _dontShow = Look.Check(L.T("عدم إظهار هذه النافذة عند التحميل (تقدر ترجعها من الإعدادات)"), !s.ShowProgressWindow);
        void Persist()
        {
            var st = Settings.Current;
            st.ProgressAutoClose = _autoClose.IsChecked == true;
            st.ProgressOpenFile = _openFile.IsChecked == true;
            st.ProgressOpenFolder = _openFolder.IsChecked == true;
            st.ShowProgressWindow = _dontShow.IsChecked != true;
            st.Save();
        }
        foreach (var c in new[] { _autoClose, _openFile, _openFolder, _dontShow }) c.IsCheckedChanged += (_, _) => Persist();
        var options = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
        options.Children.Add(_autoClose);
        options.Children.Add(_openFile);
        options.Children.Add(_openFolder);
        options.Children.Add(_dontShow);

        _error.Margin = new Thickness(0, 8, 0, 0);
        _error.IsVisible = false;

        var credit = Look.Text(L.T("IBDM Pro — برمجة و تطوير ابراهيم الخزرجي"), 11, Look.Muted);
        credit.Margin = new Thickness(0, 7, 0, 0);
        credit.Opacity = 0.75;

        var root = new StackPanel { Margin = new Thickness(16, 12, 16, 10) };
        root.Children.Add(head);
        root.Children.Add(factsCard);
        root.Children.Add(progress);
        root.Children.Add(_error);
        root.Children.Add(buttonRow);
        root.Children.Add(_details);
        root.Children.Add(options);
        root.Children.Add(credit);
        Content = new ScrollViewer { Content = root };

        SetDetailsVisible(s.ProgressDetailsVisible ?? item.Kind != DownloadKind.Media);
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Closed += (_, _) => { _timer.Stop(); OpenWindows.Remove(_item.Id); };
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) Close(); };
        Refresh();
    }

    private static Grid ConnRow(string n, string done, string info, bool header = false)
    {
        var g = new Grid { Margin = new Thickness(10, header ? 4 : 2, 10, header ? 6 : 2), ColumnDefinitions = ColumnDefinitions.Parse("40,120,*") };
        var fg = header ? Look.Muted : Look.Ink;
        var a = Look.Ltr(n, 12, fg);
        var b = Look.Ltr(done, 12, fg);
        var c = Look.Text(info, 12, fg);
        Grid.SetColumn(b, 1);
        Grid.SetColumn(c, 2);
        b.TextAlignment = TextAlignment.Center;
        c.Margin = new Thickness(16, 0, 0, 0);
        g.Children.Add(a);
        g.Children.Add(b);
        g.Children.Add(c);
        return g;
    }

    private void Refresh()
    {
        var i = _item;
        var cat = Settings.Current.CategoryNamed(i.Category) ?? Settings.Current.CategoryFor(i.FileName);
        _icon.Data = Geometry.Parse(MainWindow.CategoryIcon(cat));
        _icon.Foreground = Brush.Parse(cat.Color);
        var c = Color.Parse(cat.Color);
        _iconTile.Background = new SolidColorBrush(Color.FromArgb(0x2A, c.R, c.G, c.B));
        _name.Text = i.FileName;
        Title = (i.TotalBytes > 0 && i.Status != DownloadStatus.Completed ? $"{i.Percent:0}% " : "") + i.FileName;
        string url;
        try { url = Uri.UnescapeDataString(i.PageUrl ?? i.Url); } catch (Exception) { url = i.PageUrl ?? i.Url; }
        _url.Text = url;
        ToolTip.SetTip(_url, url);

        _status.Text = i.Status switch
        {
            DownloadStatus.Downloading => i.Kind == DownloadKind.Media && i.Quality is not null ? L.F("جاري التحميل — {0}", i.Quality.TrimStart('‎')) : L.T("جاري التحميل"),
            DownloadStatus.Queued => L.T("بالانتظار (يبدأ بعد انتهاء تحميل آخر)"),
            _ => i.StatusText,
        };
        _status.Foreground = i.Status switch { DownloadStatus.Completed => Look.Green, DownloadStatus.Error => Look.Red, DownloadStatus.Paused => Look.Muted, _ => Look.Gold };
        _size.Text = i.TotalBytes > 0 ? Fmt.Size(i.TotalBytes) : L.T("غير معروف");
        _done.Text = i.TotalBytes > 0 ? $"{Fmt.Size(i.Downloaded).TrimStart('‎')}  ({i.Percent:0.##}%)" : Fmt.Size(i.Downloaded);
        _speed.Text = i.Status == DownloadStatus.Downloading ? (i.Speed > 0 ? Fmt.Speed(i.Speed) : "…") : "—";
        _eta.Text = i.Status == DownloadStatus.Downloading && i.TotalBytes > 0 ? (Fmt.Eta(i.TotalBytes - i.Downloaded, i.Speed) is { Length: > 0 } e ? e : "…") : "—";
        _resume.Text = i.Kind == DownloadKind.Media ? L.T("نعم") : i.Resumable ? L.T("نعم ✓") : L.T("لا (الخادم لا يدعمها)");
        _resume.Foreground = i.Kind == DownloadKind.Media || i.Resumable ? Look.Green : Look.Red;

        List<Segment> segs;
        lock (i.Gate) segs = i.Segments.Select(x => new Segment { Start = x.Start, End = x.End, Done = x.Done }).OrderBy(x => x.Start).ToList();
        var active = segs.Count(x => !x.Finished);
        _conns.Text = i.Kind == DownloadKind.Media ? L.F("{0} (أجزاء الملف)", Settings.Current.Connections)
            : i.Resumable ? (i.Status == DownloadStatus.Downloading ? L.F("{0} نشط من {1}", active, segs.Count) : $"{segs.Count}") : "1";

        _bar.IsIndeterminate = i.Status == DownloadStatus.Processing || (i.Status == DownloadStatus.Downloading && i.TotalBytes <= 0);
        _bar.Value = i.Status == DownloadStatus.Completed ? 100 : i.Percent;
        _bar.Foreground = i.Status switch { DownloadStatus.Error => Look.Red, DownloadStatus.Paused => Look.Muted, DownloadStatus.Completed => Look.Green, _ => Look.Accent };
        _percent.Text = i.Status == DownloadStatus.Completed ? "100%" : i.TotalBytes > 0 ? $"{i.Percent:0.#}%" : "";

        _segments.Update(segs, i.TotalBytes, i.Kind == DownloadKind.Media ? i.Percent : -1);
        _connRows.Children.Clear();
        if (i.Kind == DownloadKind.File && segs.Count > 0)
        {
            for (var n = 0; n < segs.Count; n++)
            {
                var sg = segs[n];
                var info = sg.Finished ? L.T("اكتمل") : i.Status == DownloadStatus.Downloading ? L.T("يستقبل البيانات…") : i.Status == DownloadStatus.Paused ? L.T("متوقف") : L.T("بالانتظار");
                _connRows.Children.Add(ConnRow((n + 1).ToString(), Fmt.Size(Math.Min(sg.Done, sg.End - sg.Start + 1)).TrimStart('‎'), info));
            }
        }
        else _connRows.Children.Add(ConnRow("1", Fmt.Size(i.Downloaded).TrimStart('‎'),
            i.Kind == DownloadKind.Media ? (i.Phase ?? L.T("تحميل الملف بعدة أجزاء")) : i.Status == DownloadStatus.Downloading ? L.T("يستقبل البيانات…") : i.StatusText));

        _pause.IsEnabled = i.Status != DownloadStatus.Processing;
        SetButton(_pause, i.Status is DownloadStatus.Paused or DownloadStatus.Error ? (L.T("استئناف"), Look.Icons.Play) : (L.T("إيقاف مؤقت"), Look.Icons.Pause));
        _error.Text = i.Status == DownloadStatus.Error ? "⚠ " + i.Error : "";
        _error.IsVisible = i.Status == DownloadStatus.Error;

        if (i.Status == DownloadStatus.Completed && !_finishedHandled)
        {
            _finishedHandled = true;
            Finished();
        }
        if (!_manager.Items.Contains(i)) Close(); // removed from the list
    }

    private void Finished()
    {
        _runningButtons.IsVisible = false;
        _doneButtons.IsVisible = true;
        _status.Text = L.T("✓ اكتمل التحميل");
        if (_openFile.IsChecked == true) OpenFileNow();
        if (_openFolder.IsChecked == true) Look.ShowInFinder(_item.FullPath);
        if (_autoClose.IsChecked == true) { Close(); return; }
        if (Settings.Current.ShowCompleteWindow && _openFile.IsChecked != true)
        {
            Close();
            CompleteWindow.Show(_item);
            return;
        }
        Activate();
    }

    private void OpenFileNow()
    {
        if (File.Exists(_item.FullPath) || Directory.Exists(_item.FullPath)) Look.Open(_item.FullPath);
        else _ = Look.Message(this, L.T("الملف غير موجود"), _item.FullPath);
    }

    private static void SetButton(Button b, (string Text, string Icon) v)
    {
        if (b.Content is StackPanel sp && sp.Children.Count == 2 && sp.Children[1] is TextBlock t && t.Text != v.Text)
        {
            t.Text = v.Text;
            if (sp.Children[0] is PathIcon g) g.Data = Geometry.Parse(v.Icon);
        }
    }

    private void TogglePause()
    {
        if (_item.Status is DownloadStatus.Paused or DownloadStatus.Error) _manager.Resume(_item);
        else _manager.Pause(_item);
        Refresh();
    }

    /// <summary>"Cancel download": stops it and closes this window. The download stays in the list as paused,
    /// with what was already downloaded, so it can be resumed later (deleting is done from the main window).</summary>
    private void Cancel()
    {
        _manager.Pause(_item);
        Close();
    }

    private void ToggleDetails()
    {
        var show = !_details.IsVisible;
        SetDetailsVisible(show, persist: true);
    }

    private void SetDetailsVisible(bool show, bool persist = false)
    {
        _details.IsVisible = show;
        SetButton(_toggleDetails, show ? (L.T("إخفاء التفاصيل"), Look.Icons.List) : (L.T("عرض التفاصيل"), Look.Icons.List));
        if (persist)
        {
            var settings = Settings.Current;
            settings.ProgressDetailsVisible = show;
            settings.Save();
        }
    }

    /// <summary>"Into the app": the download keeps going in the main window's list.</summary>
    private void SendToApp()
    {
        Close();
        MacApp.Instance.ShowMain();
        MacApp.Instance.Main.Select(_item);
    }
}

/// <summary>One bar showing where every connection started and how far it has got.</summary>
public sealed class SegmentBar : Control
{
    private List<Segment> _segs = [];
    private long _total;
    private double _mediaPercent = -1;

    public SegmentBar() { Height = 16; FlowDirection = FlowDirection.LeftToRight; }

    public void Update(List<Segment> segs, long total, double mediaPercent)
    {
        _segs = segs;
        _total = total;
        _mediaPercent = mediaPercent;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0) return;
        dc.DrawRectangle(Look.Card, new Pen(Look.Line, 1), new Rect(0, 0, w, h), 3, 3);
        if (_mediaPercent >= 0)
        {
            var fw = w * Math.Clamp(_mediaPercent, 0, 100) / 100;
            dc.DrawRectangle(Look.Accent, null, new Rect(0, 1, fw, h - 2), 3, 3);
            return;
        }
        if (_total <= 0) return;
        double X(long b) => b * w / _total;
        foreach (var s in _segs)
        {
            var done = Math.Min(s.Done, s.End - s.Start + 1);
            if (done > 0)
            {
                var a = X(s.Start);
                var b = X(s.Start + done);
                dc.DrawRectangle(Look.Accent, null, new Rect(Math.Min(a, b), 1, Math.Max(1, Math.Abs(b - a)), h - 2));
            }
            dc.DrawRectangle(Look.Ink, null, new Rect(X(s.Start), 0, 1.2, h));
        }
    }
}
