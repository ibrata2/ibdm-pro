using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace IbdmPro.Mac;

/// <summary>The icon in the menu bar at the top: the app keeps running there so the browser can always hand
/// downloads to it (the same menu as the Windows tray icon).</summary>
public sealed class Tray : IDisposable
{
    private readonly TrayIcon _icon;
    private readonly string _name = MacApp.ProductName;
    private bool _unread;

    public Tray(MacApp app)
    {
        var menu = new NativeMenu();
        void Add(string text, Action a)
        {
            var mi = new NativeMenuItem(text);
            mi.Click += (_, _) => a();
            menu.Items.Add(mi);
        }
        void Sep() => menu.Items.Add(new NativeMenuItemSeparator());
        Add(L.T("فتح البرنامج"), app.ShowMain);
        Add(L.T("إضافة رابط…"), () => { app.ShowMain(); app.Main.AddUrl(); });
        Add(L.T("إضافة تورنت"), () => TorrentWindow.Open());
        Add(L.T("بحث التورنت"), () => TorrentSearchWindow.Open());
        Add(L.T("الرسائل"), () => { app.ShowMain(); MessagesWindow.Show(app.Main); });
        Sep();
        Add(L.T("استئناف الكل"), () => app.Manager.ResumeAll());
        Add(L.T("إيقاف الكل"), () => app.Manager.PauseAll());
        Sep();
        Add(L.T("فتح مجلد التحميلات"), () => { Directory.CreateDirectory(Settings.Current.DownloadRoot); Look.Open(Settings.Current.DownloadRoot); });
        Add(L.T("الإعدادات"), () => { app.ShowMain(); app.Main.OpenSettings(); });
        Add(L.T("البحث عن تحديث…"), () => { app.ShowMain(); Updater.ShowWindow(app.Main); });
        Sep();
        Add(L.T("خروج"), app.Quit);

        Bitmap? bmp = null;
        try
        {
            using var s = typeof(Tray).Assembly.GetManifestResourceStream("tray.png") ?? typeof(Tray).Assembly.GetManifestResourceStream("icon.png");
            if (s is not null) bmp = new Bitmap(s);
        }
        catch (Exception) { }
        _icon = new TrayIcon { ToolTipText = _name, Menu = menu, IsVisible = true };
        if (bmp is not null) _icon.Icon = new WindowIcon(bmp);
        _icon.Clicked += (_, _) => app.ShowMain();
        TrayIcon.SetIcons(Avalonia.Application.Current!, [_icon]);
    }

    public void SetTooltip(string text) => _icon.ToolTipText = _unread ? text + " • " + L.T("رسالة جديدة") : text;

    public void SetUnread(bool on)
    {
        _unread = on;
        SetTooltip(_name);
    }

    public void Dispose()
    {
        _icon.IsVisible = false;
        _icon.Dispose();
    }
}
