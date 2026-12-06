using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IbdmPro.Core;

namespace IbdmPro.App;

/// <summary>«اكتمل التحميل» (like IDM's "Download complete"): open the file, open with…, open the folder, move or copy
/// it to the desktop or another folder — or drag its icon anywhere (the same drive moves it, another drive copies it).</summary>
public sealed class CompleteWindow : Window
{
    private static CompleteWindow? _open;
    private DownloadItem _item;
    private int _more;

    private readonly TextBlock _icon = Ui.Glyph("", 34, Theme.Gold);
    private readonly Border _tile = new() { Width = 76, Height = 76, CornerRadius = new CornerRadius(16), Cursor = Cursors.Hand };
    private readonly TextBlock _name = Ui.Text("", 15, Theme.Ink, bold: true);
    private readonly TextBlock _size = Ui.Ltr("", 12.5, Theme.Muted);
    private readonly TextBlock _where = Ui.Ltr("", 12, Theme.Muted);
    private readonly TextBlock _note = Ui.Text("", 12, Theme.Muted, wrap: TextWrapping.Wrap);
    private readonly TextBlock _moreText = Ui.Text("", 12, Theme.Gold, wrap: TextWrapping.Wrap);

    /// <summary>Shows the window for a finished download; when one is already open it switches to the newest file.</summary>
    public static void Show(DownloadItem item)
    {
        if (_open is { IsVisible: true } w)
        {
            if (w._item != item) w._more++;
            w.Fill(item);
            Ui.ForceFront(w);
            return;
        }
        _open = new CompleteWindow(item);
        _open.Closed += (_, _) => _open = null;
        _open.Show();
        Ui.ForceFront(_open);
    }

    /// <summary>For the build's snapshots.</summary>
    public static Window Preview(DownloadItem item) => new CompleteWindow(item);

    private CompleteWindow(DownloadItem item)
    {
        _item = item;
        Ui.Setup(this, L.T("اكتمل التحميل"), 600, 420);
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

        var ok = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        ok.Children.Add(Ui.Glyph("", 20, Theme.Green));
        var okText = Ui.Text(L.T("اكتمل التحميل"), 17, Theme.Green, bold: true);
        okText.Margin = new Thickness(8, 0, 0, 0);
        ok.Children.Add(okText);
        root.Children.Add(ok);

        // the file: its icon can be dragged out like a file in a folder
        var head = new DockPanel();
        var tileBox = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        _tile.Child = _icon;
        _tile.ToolTip = L.T("اسحب الملف إلى سطح المكتب أو أي مجلد");
        tileBox.Children.Add(_tile);
        var drag = Ui.Text(L.T("اسحبني"), 11, Theme.Muted);
        drag.HorizontalAlignment = HorizontalAlignment.Center;
        drag.Margin = new Thickness(0, 4, 0, 0);
        tileBox.Children.Add(drag);
        DockPanel.SetDock(tileBox, Dock.Left);
        head.Children.Add(tileBox);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        _name.HorizontalAlignment = HorizontalAlignment.Left;
        info.Children.Add(_name);
        _size.HorizontalAlignment = HorizontalAlignment.Left;
        _size.Margin = new Thickness(0, 4, 0, 0);
        info.Children.Add(_size);
        _where.HorizontalAlignment = HorizontalAlignment.Left;
        _where.TextTrimming = TextTrimming.CharacterEllipsis;
        _where.Margin = new Thickness(0, 2, 0, 0);
        info.Children.Add(_where);
        head.Children.Add(info);
        root.Children.Add(Ui.Card(head, new Thickness(14, 12, 14, 12)));
        FileDrag.Attach(_tile, () => [_item], () => Fill(_item));

        _note.Text = L.T("اسحب أيقونة الملف إلى سطح المكتب أو أي مجلد: على نفس القرص يُنقل، وعلى قرص ثاني يُنسخ. للنسخ دائماً اضغط Ctrl، وللنقل اضغط Shift.");
        _note.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(_note);

        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        var open = Ui.Button(L.T("فتح"), "", Theme.PrimaryButton, () => { if (Check()) { Ui.Open(_item.FullPath); Close(); } });
        open.IsDefault = true;
        var openWith = Ui.Button(L.T("فتح بواسطة…"), "", Theme.Button, () =>
        {
            if (!Check() || Directory.Exists(_item.FullPath)) return;
            try { Process.Start("rundll32.exe", $"shell32.dll,OpenAs_RunDLL {_item.FullPath}"); Close(); }
            catch (Exception e) { Ui.Message(this, L.T("تعذر الفتح"), e.Message); }
        });
        var folder = Ui.Button(L.T("فتح المجلد"), "", Theme.Button, () => { Ui.ShowInFolder(_item.FullPath); Close(); });
        var desktop = Ui.Button(L.T("إلى سطح المكتب"), "", Theme.Button, null);
        desktop.Click += (_, _) => Menu(desktop, FileTransfer.Desktop);
        var other = Ui.Button(L.T("إلى مجلد…"), "", Theme.Button, null);
        other.Click += (_, _) => Menu(other, null);
        var close = Ui.Button(L.T("إغلاق"), style: Theme.Button, click: Close);
        close.IsCancel = true;
        foreach (var b in new[] { open, openWith, folder, desktop, other, close }) { b.Margin = new Thickness(0, 0, 8, 8); buttons.Children.Add(b); }
        root.Children.Add(buttons);

        _moreText.Margin = new Thickness(0, 2, 0, 0);
        _moreText.Visibility = Visibility.Collapsed;
        root.Children.Add(_moreText);

        var dontShow = Ui.Check(L.T("عدم إظهار هذه النافذة بعد كل تحميل (تقدر ترجعها من الإعدادات)"), !Settings.Current.ShowCompleteWindow);
        dontShow.Margin = new Thickness(0, 10, 0, 0);
        void Persist() { Settings.Current.ShowCompleteWindow = dontShow.IsChecked != true; Settings.Current.Save(); }
        dontShow.Checked += (_, _) => Persist();
        dontShow.Unchecked += (_, _) => Persist();
        root.Children.Add(dontShow);

        Content = root;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Fill(item);
    }

    private void Fill(DownloadItem item)
    {
        _item = item;
        var cat = Settings.Current.CategoryNamed(item.Category) ?? Settings.Current.CategoryFor(item.FileName);
        _icon.Text = Directory.Exists(item.FullPath) ? "" : cat.Icon;
        _icon.Foreground = Theme.Br(cat.Color);
        var c = (Color)ColorConverter.ConvertFromString(cat.Color);
        _tile.Background = new SolidColorBrush(Color.FromArgb(0x2A, c.R, c.G, c.B));
        _name.Text = item.FileName;
        _name.FlowDirection = Ui.DirectionOf(item.FileName);
        _name.ToolTip = item.FileName;
        long size = item.TotalBytes;
        try { if (File.Exists(item.FullPath)) size = new FileInfo(item.FullPath).Length; } catch (Exception) { }
        _size.Text = size > 0 ? Fmt.Size(size) : "";
        _where.Text = item.Folder;
        _where.ToolTip = item.FullPath;
        if (_more > 0)
        {
            _moreText.Text = L.F("واكتمل {0} تحميل آخر — تلكاها بقسم «مكتملة».", _more);
            _moreText.Visibility = Visibility.Visible;
        }
    }

    private bool Check()
    {
        if (FileTransfer.Exists(_item.FullPath)) return true;
        Ui.Message(this, L.T("الملف غير موجود"), _item.FullPath);
        return false;
    }

    /// <summary>"Move" / "Copy" for the desktop (folder given) or for a folder chosen now (folder null).</summary>
    private void Menu(Button owner, string? folder)
    {
        var menu = new ContextMenu { PlacementTarget = owner, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var move in new[] { true, false })
        {
            var mi = new MenuItem { Header = folder is null ? (move ? L.T("نقل إلى مجلد آخر…") : L.T("نسخ إلى مجلد آخر…")) : (move ? L.T("نقل إلى سطح المكتب") : L.T("نسخ إلى سطح المكتب")) };
            mi.Click += (_, _) => Transfer(folder, move);
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    private void Transfer(string? folder, bool move)
    {
        if (!Check()) return;
        if (folder is null)
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = move ? L.T("نقل إلى مجلد آخر…") : L.T("نسخ إلى مجلد آخر…") };
            if (d.ShowDialog(this) != true) return;
            folder = d.FolderName;
        }
        try
        {
            var to = FileTransfer.Transfer(_item, folder, move, IbdmApp.Instance.Manager);
            IbdmApp.Instance.Main.Sync();
            Fill(_item);
            _note.Text = (move ? L.T("✓ تم نقل الملف إلى:") : L.T("✓ تم نسخ الملف إلى:")) + " " + to;
            _note.Foreground = Theme.Green;
        }
        catch (Exception e) { Ui.Message(this, move ? L.T("تعذر نقل الملف") : L.T("تعذر نسخ الملف"), e.Message); }
    }
}

/// <summary>Dragging finished downloads out of the app, like files out of a folder: Explorer moves them on the same
/// drive and copies them to another one. A moved file is found again so the list keeps pointing at it.</summary>
public static class FileDrag
{
    /// <summary>True while a drag started here is in progress (the window ignores it as a drop).</summary>
    public static bool Busy { get; private set; }

    public static void Attach(UIElement element, Func<List<DownloadItem>> items, Action? after = null, Func<MouseButtonEventArgs, bool>? canStart = null)
    {
        Point? start = null;
        element.PreviewMouseLeftButtonDown += (_, e) => start = canStart is null || canStart(e) ? e.GetPosition(element) : null;
        element.PreviewMouseLeftButtonUp += (_, _) => start = null;
        element.PreviewMouseMove += (_, e) =>
        {
            if (start is not { } s || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(element);
            if (Math.Abs(p.X - s.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - s.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            var list = items().Where(i => i.Status == DownloadStatus.Completed && FileTransfer.Exists(i.FullPath)).ToList();
            if (list.Count == 0) return;
            e.Handled = true;
            Run(element, list, after);
        };
    }

    private static void Run(DependencyObject source, List<DownloadItem> list, Action? after)
    {
        var data = new DataObject(DataFormats.FileDrop, list.Select(i => i.FullPath).ToArray());
        Busy = true;
        try { DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
        catch (Exception e) { Log.Write($"drag out: {e.Message}"); }
        finally { Busy = false; }
        _ = FollowAsync(list, after);
    }

    /// <summary>Explorer may finish moving a moment after the drop: looks a few times for files that left their folder.</summary>
    private static async Task FollowAsync(List<DownloadItem> list, Action? after)
    {
        for (var n = 0; n < 6; n++)
        {
            await Task.Delay(n == 0 ? 400 : 1000);
            var gone = list.Where(i => !FileTransfer.Exists(i.FullPath)).ToList();
            if (gone.Count == 0) break;
            var folders = ExplorerFolders().Concat(FileTransfer.CommonFolders());
            if (FileTransfer.Relocate(gone, folders, IbdmApp.Instance.Manager) == gone.Count) break;
        }
        IbdmApp.Instance.Main.Sync();
        after?.Invoke();
    }

    /// <summary>The folders open in File Explorer windows right now (where a file is usually dropped).</summary>
    private static List<string> ExplorerFolders()
    {
        var list = new List<string>();
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null) return list;
            dynamic shell = Activator.CreateInstance(type)!;
            foreach (dynamic w in shell.Windows())
            {
                try
                {
                    string path = w.Document.Folder.Self.Path;
                    if (Directory.Exists(path)) list.Add(path);
                }
                catch (Exception) { }
            }
        }
        catch (Exception e) { Log.Write($"explorer folders: {e.Message}"); }
        return list;
    }
}
