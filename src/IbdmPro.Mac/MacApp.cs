using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace IbdmPro.Mac;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        _ = Settings.Current; // loads the settings, which also sets the language (L.Lang) before any window exists
        L.Brand = MacApp.ProductName;
        if (args.Length > 1 && args[0] == "--snapshot")
        {
            // Render every window to pictures with sample data, without touching the real settings or list.
            Paths.AppDataOverride = Path.Combine(Path.GetTempPath(), "IBDM snapshot " + Guid.NewGuid().ToString("N")[..6]);
            Environment.SetEnvironmentVariable("IBDM_SNAPSHOT", "1");
            if (args.Length > 3 && args[2] == "--theme") Settings.Current.Theme = args[3];
            if (args.Length > 5 && args[4] == "--lang") { Settings.Current.Language = args[5]; L.Lang = args[5]; }
            AppBuilder.Configure(() => new MacApp { Snapshot = true })
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .With(new SkiaOptions { MaxGpuResourceSizeBytes = 64 * 1024 * 1024 })
                .SetupWithoutStarting();
            var app = MacApp.Instance;
            app.Manager = new DownloadManager();
            app.Main = new MainWindow(app.Manager);
            Snapshots.Run(app, Path.GetFullPath(args[1]));
            app.Manager.Dispose();
            return 0;
        }
        if (args.Length > 1 && args[0] == "--check-update")
        {
            try
            {
                var r = Updater.LatestAsync().GetAwaiter().GetResult();
                File.WriteAllText(args[1], r is null ? $"current={MacApp.Version} latest=none asset={Updater.AssetName}" : $"current={MacApp.Version} latest={r.Version} newer={r.Version > Updater.Current} size={r.Size} url={r.SetupUrl}");
            }
            catch (Exception e) { File.WriteAllText(args[1], "error: " + e.Message); }
            return 0;
        }

        MacIntegration.PrepareTools(MacApp.BundleResources);

        // Opened from a magnet link or a .torrent file when the app was not running yet (macOS usually sends
        // these as an "open" event instead, handled in MacApp).
        var torrent = args.FirstOrDefault(a => Torrents.IsMagnet(a) || (Torrents.IsTorrentFile(a) && File.Exists(a)));
        if (torrent is not null && !Torrents.IsMagnet(torrent)) torrent = Path.GetFullPath(torrent);
        // Already running (maybe hidden in the menu bar): hand it the torrent, or ask it to show its window, and leave.
        if (!args.Contains("--restart"))
        {
            if (torrent is not null && LocalServer.TrySendTorrent(torrent)) return 0;
            if (torrent is null && LocalServer.TryShowRunning()) return 0;
        }
        else Thread.Sleep(1500);

        return AppBuilder.Configure(() => new MacApp { Background = args.Contains("--background") && torrent is null, StartupTorrent = torrent })
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
}

/// <summary>The app: owns the download manager, the local server for the browser extension, the menu bar icon and the main window.</summary>
public sealed class MacApp : Application
{
    public const string ProductName = "IBRA Download Manager";
    public static string Version { get; } =
        (typeof(MacApp).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0");

    /// <summary>…/IBRA Download Manager.app/Contents/Resources, or null when not run from the app bundle.</summary>
    public static string? BundleResources
    {
        get
        {
            var r = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources"));
            return Directory.Exists(r) && AppContext.BaseDirectory.Contains(".app/", StringComparison.Ordinal) ? r : null;
        }
    }

    public static MacApp Instance { get; private set; } = null!;
    public DownloadManager Manager { get; set; } = null!;
    public LocalServer? Server { get; private set; }
    public Tray? Tray { get; private set; }
    public MainWindow Main { get; set; } = null!;
    public bool Quitting { get; private set; }
    public bool Snapshot { get; init; }
    public new bool Background { get; init; }
    public string? StartupTorrent { get; init; }

    public MacApp()
    {
        Instance = this;
        Name = ProductName;
    }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Look.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        Resources["SystemAccentColor"] = Avalonia.Media.Color.Parse(Look.Acc.Base);
        Resources["SystemAccentColorDark1"] = Avalonia.Media.Color.Parse(Look.Acc.Base);
        Resources["SystemAccentColorLight1"] = Avalonia.Media.Color.Parse(Look.Acc.Hi);
        Resources["SystemAccentColorLight2"] = Avalonia.Media.Color.Parse(Look.Acc.Hi);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (Snapshot || ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        Log.Write($"IBDM {Version} (macOS) started");
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Write($"unhandled: {e.Exception}");
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"fatal: {e.ExceptionObject}");
        var settings = Settings.Current;
        MacIntegration.ApplyAutoStart(settings.StartWithWindows);
        MacIntegration.ApplyTorrentHandler(settings.TorrentOpenWithApp);

        Manager = new DownloadManager();
        Manager.Limiter.BytesPerSecond = settings.SpeedLimitKBps * 1024L;
        Manager.ItemCompleted += item => Dispatcher.UIThread.Post(() =>
        {
            // the progress window (when open) turns into «اكتمل التحميل» by itself
            if (Settings.Current.ShowCompleteWindow && !ProgressWindow.IsOpenFor(item)) CompleteWindow.Show(item);
            else if (Settings.Current.NotifyOnComplete) Notify(L.T("اكتمل التحميل"), item.FileName);
        });
        Manager.UserStarted += item => Dispatcher.UIThread.Post(() =>
        {
            if (Settings.Current.ShowProgressWindow) ProgressWindow.Open(item, Manager);
        });
        Manager.ItemFailed += item => Dispatcher.UIThread.Post(() => Notify(L.T("فشل التحميل"), $"{item.FileName}\n{item.Error}"));

        Main = new MainWindow(Manager);
        try { Tray = new Tray(this); }
        catch (Exception e) { Log.Write($"tray: {e.Message}"); }

        // magnet links and .torrent files opened from Safari, Finder or any app while running (or to start it)
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime act)
        {
            act.Activated += (_, e) =>
            {
                if (e is ProtocolActivatedEventArgs p && p.Kind == ActivationKind.OpenUri) Dispatcher.UIThread.Post(() => OpenTorrentOrLink(p.Uri.OriginalString));
                else if (e is FileActivatedEventArgs f)
                    foreach (var file in f.Files) if (file.TryGetLocalPath() is { } path) Dispatcher.UIThread.Post(() => OpenTorrentOrLink(path));
                if (e.Kind == ActivationKind.Reopen) Dispatcher.UIThread.Post(ShowMain);
            };
        }

        try
        {
            Server = new LocalServer { Version = Version };
            Server.Captured += req => Dispatcher.UIThread.Post(() => Capture.Handle(req));
            Server.ShowRequested += () => Dispatcher.UIThread.Post(ShowMain);
            Server.Start();
        }
        catch (Exception ex)
        {
            Log.Write($"server: {ex.Message}");
            Server = null;
        }

        Manager.Begin();
        if (!Background) ShowMain();
        if (StartupTorrent is { } t) Dispatcher.UIThread.Post(() => OpenTorrentOrLink(t), DispatcherPriority.ApplicationIdle);
        _ = Updater.CheckInBackground();
        _ = MessageCenter.RunInBackground();
        _ = StoreCenter.RunInBackground();
        Scheduler.Start();
        YtDlp.AutoUpdateOnFailure = settings.AutoUpdateEngine;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMinutes(1));
            while (true)
            {
                if (Settings.Current.AutoUpdateEngine) await YtDlp.AutoUpdateIfDue(TimeSpan.FromHours(20));
                await Task.Delay(TimeSpan.FromHours(4));
            }
        });

        if (!settings.HasSeenWelcome)
        {
            settings.HasSeenWelcome = true;
            settings.Save();
            Dispatcher.UIThread.Post(() => ExtensionGuide.Show(Main), DispatcherPriority.ApplicationIdle);
        }
        if (Server is null)
            Dispatcher.UIThread.Post(() => _ = Look.Message(Main, L.T("تنبيه"), L.F("المنفذ {0} مستخدم من برنامج آخر، لذلك لن تصل التحميلات من المتصفح. أغلق البرنامج الآخر ثم أعد تشغيل IBDM Pro.", Settings.Port)));
    }

    private void OpenTorrentOrLink(string s)
    {
        if (Torrents.IsMagnet(s) || Torrents.IsTorrentFile(s)) TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = s });
        else if (s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Capture.Handle(new CaptureRequest { Kind = "link", Url = s });
    }

    public void ShowMain()
    {
        if (Main is null) return;
        Main.Show();
        if (Main.WindowState == WindowState.Minimized) Main.WindowState = WindowState.Normal;
        Main.Activate();
    }

    public void Notify(string title, string text)
    {
        if (Snapshot) return;
        Look.Notify(title, text.Length > 200 ? text[..200] : text);
    }

    /// <summary>Closes and starts again (used after changing the colours or the language).</summary>
    public void Restart()
    {
        try
        {
            if (Updater.BundlePath is { } app) System.Diagnostics.Process.Start("/bin/bash", ["-c", $"sleep 1.5; open -n \"{app}\" --args --restart"]);
            else if (Environment.ProcessPath is { } exe) System.Diagnostics.Process.Start(exe, "--restart");
        }
        catch (Exception e) { Log.Write($"restart: {e.Message}"); return; }
        Quit();
    }

    public void Quit()
    {
        Quitting = true;
        try { Task.Run(Torrents.ShutdownAsync).Wait(TimeSpan.FromSeconds(6)); } catch (Exception e) { Log.Write($"torrent quit: {e.Message}"); }
        Manager.Dispose();
        Server?.Dispose();
        Tray?.Dispose();
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
