using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace IbdmPro.Mac;

/// <summary>«اكتمل التحميل» (like IDM's "Download complete"): open the file, show it in Finder, move or copy it to the
/// desktop or another folder — or drag its icon anywhere (the same disk moves it, another disk copies it).</summary>
public sealed class CompleteWindow : Window
{
    private static CompleteWindow? _open;
    private DownloadItem _item;
    private int _more;

    private readonly PathIcon _icon = new() { Width = 36, Height = 36 };
    private readonly Border _tile = new() { Width = 76, Height = 76, CornerRadius = new CornerRadius(16), Cursor = new Cursor(StandardCursorType.Hand) };
    private readonly TextBlock _name = Look.Text("", 15, Look.Ink, bold: true);
    private readonly TextBlock _size = Look.Ltr("", 12.5, Look.Muted);
    private readonly TextBlock _where = Look.Ltr("", 12, Look.Muted);
    private readonly TextBlock _note = Look.Text("", 12, Look.Muted, wrap: true);
    private readonly TextBlock _moreText = Look.Text("", 12, Look.Gold, wrap: true);

    public static void Show(DownloadItem item)
    {
        if (_open is { IsVisible: true } w)
        {
            if (w._item != item) w._more++;
            w.Fill(item);
            w.Activate();
            return;
        }
        _open = new CompleteWindow(item);
        _open.Closed += (_, _) => _open = null;
        _open.Show();
        _open.Activate();
    }

    /// <summary>For the build's snapshots.</summary>
    public static Window Preview(DownloadItem item) => new CompleteWindow(item);

    private CompleteWindow(DownloadItem item)
    {
        _item = item;
        Look.Setup(this, L.T("اكتمل التحميل"), 620, 420);
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        var ok = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 14) };
        ok.Children.Add(Look.Icon(Look.Icons.CheckCircle, 20, Look.Green));
        ok.Children.Add(Look.Text(L.T("اكتمل التحميل"), 17, Look.Green, bold: true));
        root.Children.Add(ok);

        var head = new DockPanel();
        var tileBox = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        _tile.Child = _icon;
        ToolTip.SetTip(_tile, L.T("اسحب الملف إلى سطح المكتب أو أي مجلد"));
        tileBox.Children.Add(_tile);
        var drag = Look.Text(L.T("اسحبني"), 11, Look.Muted);
        drag.HorizontalAlignment = HorizontalAlignment.Center;
        drag.Margin = new Thickness(0, 4, 0, 0);
        tileBox.Children.Add(drag);
        DockPanel.SetDock(tileBox, Dock.Left);
        head.Children.Add(tileBox);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        info.Children.Add(_name);
        _size.Margin = new Thickness(0, 4, 0, 0);
        _size.HorizontalAlignment = HorizontalAlignment.Left;
        info.Children.Add(_size);
        _where.TextTrimming = TextTrimming.CharacterEllipsis;
        _where.HorizontalAlignment = HorizontalAlignment.Left;
        _where.Margin = new Thickness(0, 2, 0, 0);
        info.Children.Add(_where);
        head.Children.Add(info);
        root.Children.Add(Look.CardBox(head, 14));
        FileDrag.Attach(_tile, () => [_item], () => Fill(_item));

        _note.Text = L.T("اسحب أيقونة الملف إلى سطح المكتب أو أي مجلد: على نفس القرص يُنقل، وعلى قرص ثاني يُنسخ. للنسخ دائماً اضغط Option ⌥، وللنقل اضغط Command ⌘.");
        _note.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(_note);

        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        var open = Look.Button(L.T("فتح"), Look.Icons.File, true, () => { if (Check()) { Look.Open(_item.FullPath); Close(); } });
        open.IsDefault = true;
        var folder = Look.Button(L.T("فتح المجلد"), Look.Icons.Folder, click: () => { Look.ShowInFinder(_item.FullPath); Close(); });
        var desktop = Look.Button(L.T("إلى سطح المكتب"), Look.Icons.Desktop);
        desktop.Flyout = Menu(FileTransfer.Desktop);
        var other = Look.Button(L.T("إلى مجلد…"), Look.Icons.FolderMove);
        other.Flyout = Menu(null);
        var close = Look.Button(L.T("إغلاق"), click: Close);
        close.IsCancel = true;
        foreach (var b in new[] { open, folder, desktop, other, close }) { b.Margin = new Thickness(0, 0, 8, 8); buttons.Children.Add(b); }
        root.Children.Add(buttons);

        _moreText.Margin = new Thickness(0, 2, 0, 0);
        _moreText.IsVisible = false;
        root.Children.Add(_moreText);

        var dontShow = Look.Check(L.T("عدم إظهار هذه النافذة بعد كل تحميل (تقدر ترجعها من الإعدادات)"), !Settings.Current.ShowCompleteWindow);
        dontShow.Margin = new Thickness(0, 10, 0, 0);
        dontShow.IsCheckedChanged += (_, _) => { Settings.Current.ShowCompleteWindow = dontShow.IsChecked != true; Settings.Current.Save(); };
        root.Children.Add(dontShow);

        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Fill(item);
    }

    private void Fill(DownloadItem item)
    {
        _item = item;
        var cat = Settings.Current.CategoryNamed(item.Category) ?? Settings.Current.CategoryFor(item.FileName);
        _icon.Data = Geometry.Parse(Directory.Exists(item.FullPath) ? Look.Icons.Folder : MainWindow.CategoryIcon(cat));
        _icon.Foreground = Brush.Parse(cat.Color);
        var c = Color.Parse(cat.Color);
        _tile.Background = new SolidColorBrush(Color.FromArgb(0x2A, c.R, c.G, c.B));
        _name.Text = item.FileName;
        ToolTip.SetTip(_name, item.FileName);
        long size = item.TotalBytes;
        try { if (File.Exists(item.FullPath)) size = new FileInfo(item.FullPath).Length; } catch (Exception) { }
        _size.Text = size > 0 ? Fmt.Size(size) : "";
        _where.Text = item.Folder;
        ToolTip.SetTip(_where, item.FullPath);
        if (_more > 0)
        {
            _moreText.Text = L.F("واكتمل {0} تحميل آخر — تلكاها بقسم «مكتملة».", _more);
            _moreText.IsVisible = true;
        }
    }

    private bool Check()
    {
        if (FileTransfer.Exists(_item.FullPath)) return true;
        _ = Look.Message(this, L.T("الملف غير موجود"), _item.FullPath);
        return false;
    }

    private MenuFlyout Menu(string? folder)
    {
        var menu = new MenuFlyout();
        foreach (var move in new[] { true, false })
        {
            var mi = new MenuItem { Header = folder is null ? (move ? L.T("نقل إلى مجلد آخر…") : L.T("نسخ إلى مجلد آخر…")) : (move ? L.T("نقل إلى سطح المكتب") : L.T("نسخ إلى سطح المكتب")) };
            mi.Click += async (_, _) => await Transfer(folder, move);
            menu.Items.Add(mi);
        }
        return menu;
    }

    private async Task Transfer(string? folder, bool move)
    {
        if (!Check()) return;
        folder ??= await Look.PickFolder(this, move ? L.T("نقل إلى مجلد آخر…") : L.T("نسخ إلى مجلد آخر…"));
        if (folder is null) return;
        try
        {
            var to = FileTransfer.Transfer(_item, folder, move, MacApp.Instance.Manager);
            MacApp.Instance.Main.Sync(true);
            Fill(_item);
            _note.Text = (move ? L.T("✓ تم نقل الملف إلى:") : L.T("✓ تم نسخ الملف إلى:")) + " " + to;
            _note.Foreground = Look.Green;
        }
        catch (Exception e) { await Look.Message(this, move ? L.T("تعذر نقل الملف") : L.T("تعذر نسخ الملف"), e.Message); }
    }
}

/// <summary>Dragging finished downloads out of the app, like files out of a Finder window: Finder moves them on the same
/// disk and copies them to another one. A moved file is found again so the list keeps pointing at it.</summary>
public static class FileDrag
{
    public static bool Busy { get; private set; }

    public static void Attach(Control element, Func<List<DownloadItem>> items, Action? after = null, Func<PointerPressedEventArgs, bool>? canStart = null)
    {
        Point? start = null;
        List<DownloadItem>? list = null;
        List<IStorageItem>? files = null;
        element.AddHandler(InputElement.PointerPressedEvent, async (_, e) =>
        {
            start = null;
            files = null;
            if (!e.GetCurrentPoint(element).Properties.IsLeftButtonPressed || (canStart is not null && !canStart(e))) return;
            start = e.GetPosition(element);
            // the files are looked up now, so the drag can start the moment the mouse moves
            await Task.Yield();
            list = items().Where(i => i.Status == DownloadStatus.Completed && FileTransfer.Exists(i.FullPath)).ToList();
            if (list.Count == 0 || TopLevel.GetTopLevel(element)?.StorageProvider is not { } sp) return;
            var found = new List<IStorageItem>();
            foreach (var i in list)
            {
                IStorageItem? f = Directory.Exists(i.FullPath) ? await sp.TryGetFolderFromPathAsync(i.FullPath) : await sp.TryGetFileFromPathAsync(i.FullPath);
                if (f is not null) found.Add(f);
            }
            files = found;
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        element.AddHandler(InputElement.PointerReleasedEvent, (_, _) => start = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        element.AddHandler(InputElement.PointerMovedEvent, async (_, e) =>
        {
            if (start is not { } s || files is not { Count: > 0 } f || list is null || !e.GetCurrentPoint(element).Properties.IsLeftButtonPressed) return;
            var p = e.GetPosition(element);
            if (Math.Abs(p.X - s.X) < 5 && Math.Abs(p.Y - s.Y) < 5) return;
            start = null;
            var data = new DataObject();
            data.Set(DataFormats.Files, f);
            Busy = true;
            try { await DragDrop.DoDragDrop(e, data, DragDropEffects.Copy | DragDropEffects.Move); }
            catch (Exception ex) { Log.Write($"drag out: {ex.Message}"); }
            finally { Busy = false; }
            await FollowAsync(list, after);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>Finder may finish moving a moment after the drop: looks a few times for files that left their folder.</summary>
    private static async Task FollowAsync(List<DownloadItem> list, Action? after)
    {
        for (var n = 0; n < 6; n++)
        {
            await Task.Delay(n == 0 ? 400 : 1000);
            var gone = list.Where(i => !FileTransfer.Exists(i.FullPath)).ToList();
            if (gone.Count == 0) break;
            var folders = FileTransfer.CommonFolders().Concat(gone.SelectMany(Spotlight));
            if (FileTransfer.Relocate(gone, folders, MacApp.Instance.Manager) == gone.Count) break;
        }
        MacApp.Instance.Main.Sync(true);
        after?.Invoke();
    }

    /// <summary>Where Spotlight sees a file of this name in the home folder (for a drop into any other folder).</summary>
    private static IEnumerable<string> Spotlight(DownloadItem i)
    {
        var dirs = new List<string>();
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/mdfind", ["-onlyin", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $"kMDItemFSName == \"{i.FileName.Replace("\"", "\\\"")}\""])
            { RedirectStandardOutput = true, UseShellExecute = false };
            using var p = Process.Start(psi);
            if (p is null) return dirs;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(4000);
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                if (Path.GetDirectoryName(line) is { } d) dirs.Add(d);
        }
        catch (Exception) { }
        return dirs;
    }
}
