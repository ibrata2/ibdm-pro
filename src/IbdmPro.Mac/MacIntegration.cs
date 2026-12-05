using System.Diagnostics;
using System.Runtime.InteropServices;

namespace IbdmPro.Mac;

/// <summary>Things that tie the app into macOS: start at login, magnet links and .torrent files opening here, and
/// the video tools (yt-dlp, ffmpeg, deno) copied out of the app so they can update themselves.</summary>
public static class MacIntegration
{
    public const string BundleId = "com.ibraprogram.ibdm";
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string AgentFile => Path.Combine(Home, "Library", "LaunchAgents", BundleId + ".plist");
    public static string Support => Path.Combine(Home, "Library", "Application Support", MacApp.ProductName);

    /// <summary>"Start with the Mac": a LaunchAgent for this user that opens the app hidden in the menu bar.</summary>
    public static void ApplyAutoStart(bool on)
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            if (on && Environment.ProcessPath is { } exe)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AgentFile)!);
                var x = System.Security.SecurityElement.Escape(exe);
                File.WriteAllText(AgentFile, $"""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                    <plist version="1.0">
                    <dict>
                      <key>Label</key><string>{BundleId}</string>
                      <key>ProgramArguments</key><array><string>{x}</string><string>--background</string></array>
                      <key>RunAtLoad</key><true/>
                      <key>ProcessType</key><string>Interactive</string>
                    </dict>
                    </plist>
                    """);
            }
            else if (File.Exists(AgentFile)) File.Delete(AgentFile);
        }
        catch (Exception e) { Log.Write($"startup: {e.Message}"); }
    }

    /// <summary>Magnet links and .torrent files open in this app (like uTorrent). macOS may ask once to confirm.</summary>
    public static void ApplyTorrentHandler(bool on)
    {
        if (!OperatingSystem.IsMacOS() || !on) return;
        try
        {
            var id = CfString(BundleId);
            var scheme = CfString("magnet");
            var r1 = LSSetDefaultHandlerForURLScheme(scheme, id);
            var type = CfString("org.bittorrent.torrent");
            var r2 = LSSetDefaultRoleHandlerForContentType(type, 0xFFFFFFFF, id);
            Log.Write($"torrent handler: magnet={r1} torrent={r2}");
            CFRelease(id); CFRelease(scheme); CFRelease(type);
        }
        catch (Exception e) { Log.Write($"torrent handler: {e.Message}"); }
    }

    /// <summary>Copies the bundled tools and browser extension to Application Support (a place they can update
    /// themselves), once per app version, and points the engine at them.</summary>
    public static void PrepareTools(string? resources)
    {
        if (resources is null) return;
        var from = Path.Combine(resources, "tools");
        var to = Path.Combine(Support, "tools");
        try
        {
            Directory.CreateDirectory(to);
            var stamp = Path.Combine(to, ".version");
            var fresh = !File.Exists(stamp) || File.ReadAllText(stamp).Trim() != MacApp.Version;
            if (Directory.Exists(from))
            {
                foreach (var f in Directory.GetFiles(from))
                {
                    var target = Path.Combine(to, Path.GetFileName(f));
                    // yt-dlp updates itself: an older copy from the app is never put back over a newer one
                    if (File.Exists(target) && (!fresh || Path.GetFileName(f) == "yt-dlp" && File.GetLastWriteTimeUtc(target) > File.GetLastWriteTimeUtc(f))) continue;
                    File.Copy(f, target, true);
                    Run("/bin/chmod", "+x", target);
                    Run("/usr/bin/xattr", "-d", "com.apple.quarantine", target);
                }
                File.WriteAllText(stamp, MacApp.Version);
            }
            if (Directory.GetFiles(to).Length > 1) Environment.SetEnvironmentVariable("IBDM_TOOLS", to);
        }
        catch (Exception e) { Log.Write($"tools: {e.Message}"); }

        var ext = Path.Combine(resources, "extension");
        var extTo = Path.Combine(Support, "extension");
        try
        {
            if (Directory.Exists(ext))
            {
                CopyDir(ext, extTo);
                Environment.SetEnvironmentVariable("IBDM_EXTENSION", extTo);
                var ff = Path.Combine(resources, "extension-firefox");
                if (Directory.Exists(ff)) CopyDir(ff, Path.Combine(Support, "extension-firefox"));
            }
        }
        catch (Exception e) { Log.Write($"extension copy: {e.Message}"); }
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private static void Run(string exe, params string[] args)
    {
        try { using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardError = true }); p?.WaitForExit(5000); }
        catch (Exception) { }
    }

    private const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CS = "/System/Library/Frameworks/CoreServices.framework/CoreServices";

    [DllImport(CF)] private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string s, uint encoding);
    [DllImport(CF)] private static extern void CFRelease(IntPtr cf);
    [DllImport(CS)] private static extern int LSSetDefaultHandlerForURLScheme(IntPtr scheme, IntPtr bundleId);
    [DllImport(CS)] private static extern int LSSetDefaultRoleHandlerForContentType(IntPtr type, uint role, IntPtr bundleId);

    private static IntPtr CfString(string s) => CFStringCreateWithCString(IntPtr.Zero, s, 0x08000100);
}
