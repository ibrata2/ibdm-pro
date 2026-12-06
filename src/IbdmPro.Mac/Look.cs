using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace IbdmPro.Mac;

/// <summary>The colours of the app (the same red and black glass look as the Windows version).</summary>
public static class Look
{
    /// <summary>The chosen style (the same choices as on Windows); "auto" follows the Mac's light/dark setting.</summary>
    public static readonly string Mode = Settings.Current.Theme ?? "glass";
    public static readonly bool IsGlass = Mode is "glass" or "glass-white" or "glass-dark" or "glass-clear" or "auto";
    public static readonly bool IsClear = Mode == "glass-clear";
    public static readonly bool IsDark = Mode switch
    {
        "dark" or "glass-dark" => true,
        "light" or "glass" or "glass-white" => false,
        _ => MacIsDark(),
    };
    private static string P(string dark, string light) => IsDark ? dark : light;
    public static readonly (string Hi, string Base, string Lo) Acc = Mode switch
    {
        "glass-white" => ("#7D8BA0", "#3E4A5C", "#232B37"),
        "dark" => ("#E2C25A", "#D4AF37", "#B8962A"),
        "light" => ("#B98E17", "#A87F0A", "#8F6C08"),
        _ => ("#F2363F", "#D7141F", "#9E0A12"), // red glass
    };

    private static IBrush Grad(string top, string bottom) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse(top), 0), new GradientStop(Color.Parse(bottom), 1) },
    };

    /// <summary>Glass styles let the Mac's blur show through (like the frosted windows of macOS).</summary>
    private static readonly bool Snapshot = Environment.GetEnvironmentVariable("IBDM_SNAPSHOT") == "1";
    public static readonly IBrush Bg = Snapshot ? (IsDark ? Grad("#1D1D23", "#0B0B0E") : Grad("#FBFCFE", "#E8EBF1")) : IsClear ? (IsDark ? Grad("#7A0E0E12", "#99070709") : Grad("#59FFFFFF", "#80EEF1F6"))
        : IsGlass ? (IsDark ? Grad("#C81D1D23", "#D80B0B0E") : Grad("#C8FBFCFE", "#D8E8EBF1"))
        : Brush.Parse(P("#0F0F11", "#F3F3F5"));
    public static readonly IBrush Panel = Brush.Parse(IsGlass && !Snapshot ? P("#B016161B", "#B0FFFFFF") : P("#16161B", "#FFFFFF"));
    public static readonly IBrush Card = Brush.Parse(P("#1F1F26", "#FFFFFF"));
    public static readonly IBrush Hover = Brush.Parse(P("#2A2A33", "#ECECF0"));
    public static readonly IBrush Line = Brush.Parse(P("#2E2E37", "#DCDCE2"));
    public static readonly IBrush Ink = Brush.Parse(P("#F2F2F4", "#1B1B1F"));
    public static readonly IBrush Muted = Brush.Parse(P("#A0A0AA", "#6B6B75"));
    public static readonly IBrush Accent = Brush.Parse(IsDark && Mode != "dark" ? Acc.Hi : Acc.Base);
    public static readonly IBrush AccentSoft = Brush.Parse("#33" + Acc.Base.TrimStart('#'));
    public static readonly IBrush Green = Brush.Parse(P("#4CC26B", "#23914A"));
    public static readonly IBrush Red = Brush.Parse(P("#FF5A52", "#C93B26"));
    public static readonly IBrush Blue = Brush.Parse(P("#3B9BF0", "#1F7BD0"));
    /// <summary>Highlights (speed, counts…): gold in the dark styles, the accent in the light ones.</summary>
    public static readonly IBrush Gold = IsDark && Mode != "glass-dark" ? Brush.Parse("#F0B54A") : Accent;
    public static readonly IBrush OnAccent = Brush.Parse(Mode == "dark" ? "#111111" : "#FFFFFF");

    public static bool MacIsDark()
    {
        if (!OperatingSystem.IsMacOS()) return true;
        try
        {
            var p = Process.Start(new ProcessStartInfo("defaults", "read -g AppleInterfaceStyle") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(2000);
            return o.Contains("Dark", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return true; }
    }

    public static string ThemeName(string key) => key switch
    {
        "glass-white" => L.T("زجاجي أبيض"),
        "glass-dark" => L.T("زجاجي أحمر وأسود"),
        "glass-clear" => L.T("زجاجي شفاف"),
        "auto" => L.T("متناسب مع ستايل الحاسبة"),
        "light" => L.T("كلاسيكي نهاري"),
        "dark" => L.T("كلاسيكي ليلي"),
        _ => L.T("زجاجي أبيض وأحمر"),
    };

    /// <summary>Icons (Material Design shapes) drawn as paths, so they look the same on every Mac.</summary>
    public static class Icons
    {
        public const string Desktop = "M21,16H3V4H21M21,2H3C1.89,2 1,2.89 1,4V16A2,2 0 0,0 3,18H10V20H8V22H16V20H14V18H21A2,2 0 0,0 23,16V4C23,2.89 22.1,2 21,2Z";
        public const string FolderMove = "M14,18V15H10V11H14V8L19,13M20,6H12L10,4H4C2.89,4 2,4.89 2,6V18A2,2 0 0,0 4,20H20A2,2 0 0,0 22,18V8C22,6.89 21.1,6 20,6Z";
        public const string CheckCircle = "M12,2A10,10 0 0,1 22,12A10,10 0 0,1 12,22A10,10 0 0,1 2,12A10,10 0 0,1 12,2M11,16.5L18,9.5L16.59,8.09L11,13.67L7.91,10.59L6.5,12L11,16.5Z";
        public const string Plus = "M19,13H13V19H11V13H5V11H11V5H13V11H19V13Z";
        public const string Play = "M8,5.14V19.14L19,12.14L8,5.14Z";
        public const string Pause = "M14,19H18V5H14M6,19H10V5H6V19Z";
        public const string Delete = "M19,4H15.5L14.5,3H9.5L8.5,4H5V6H19M6,19A2,2 0 0,0 8,21H16A2,2 0 0,0 18,19V7H6V19Z";
        public const string Folder = "M10,4H4C2.89,4 2,4.89 2,6V18A2,2 0 0,0 4,20H20A2,2 0 0,0 22,18V8C22,6.89 21.1,6 20,6H12L10,4Z";
        public const string Search = "M9.5,3A6.5,6.5 0 0,1 16,9.5C16,11.11 15.41,12.59 14.44,13.73L14.71,14H15.5L20.5,19L19,20.5L14,15.5V14.71L13.73,14.44C12.59,15.41 11.11,16 9.5,16A6.5,6.5 0 0,1 3,9.5A6.5,6.5 0 0,1 9.5,3M9.5,5C7,5 5,7 5,9.5C5,12 7,14 9.5,14C12,14 14,12 14,9.5C14,7 12,5 9.5,5Z";
        public const string Download = "M5,20H19V18H5M19,9H15V3H9V9H5L12,16L19,9Z";
        public const string Magnet = "M3,7V13A9,9 0 0,0 12,22A9,9 0 0,0 21,13V7H17V13A5,5 0 0,1 12,18A5,5 0 0,1 7,13V7M17,5H21V2H17M3,5H7V2H3";
        public const string Link = "M3.9,12C3.9,10.29 5.29,8.9 7,8.9H11V7H7A5,5 0 0,0 2,12A5,5 0 0,0 7,17H11V15.1H7C5.29,15.1 3.9,13.71 3.9,12M8,13H16V11H8V13M17,7H13V8.9H17C18.71,8.9 20.1,10.29 20.1,12C20.1,13.71 18.71,15.1 17,15.1H13V17H17A5,5 0 0,0 22,12A5,5 0 0,0 17,7Z";
        public const string Cog = "M12,15.5A3.5,3.5 0 0,1 8.5,12A3.5,3.5 0 0,1 12,8.5A3.5,3.5 0 0,1 15.5,12A3.5,3.5 0 0,1 12,15.5M19.43,12.97C19.47,12.65 19.5,12.33 19.5,12C19.5,11.67 19.47,11.34 19.43,11L21.54,9.37C21.73,9.22 21.78,8.95 21.66,8.73L19.66,5.27C19.54,5.05 19.27,4.96 19.05,5.05L16.56,6.05C16.04,5.66 15.5,5.32 14.87,5.07L14.5,2.42C14.46,2.18 14.25,2 14,2H10C9.75,2 9.54,2.18 9.5,2.42L9.13,5.07C8.5,5.32 7.96,5.66 7.44,6.05L4.95,5.05C4.73,4.96 4.46,5.05 4.34,5.27L2.34,8.73C2.21,8.95 2.27,9.22 2.46,9.37L4.57,11C4.53,11.34 4.5,11.67 4.5,12C4.5,12.33 4.53,12.65 4.57,12.97L2.46,14.63C2.27,14.78 2.21,15.05 2.34,15.27L4.34,18.73C4.46,18.95 4.73,19.03 4.95,18.95L7.44,17.94C7.96,18.34 8.5,18.68 9.13,18.93L9.5,21.58C9.54,21.82 9.75,22 10,22H14C14.25,22 14.46,21.82 14.5,21.58L14.87,18.93C15.5,18.67 16.04,18.34 16.56,17.94L19.05,18.95C19.27,19.03 19.54,18.95 19.66,18.73L21.66,15.27C21.78,15.05 21.73,14.78 21.54,14.63L19.43,12.97Z";
        public const string Puzzle = "M20.5,11H19V7C19,5.89 18.1,5 17,5H13V3.5A2.5,2.5 0 0,0 10.5,1A2.5,2.5 0 0,0 8,3.5V5H4A2,2 0 0,0 2,7V10.8H3.5C5,10.8 6.2,12 6.2,13.5C6.2,15 5,16.2 3.5,16.2H2V20A2,2 0 0,0 4,22H7.8V20.5C7.8,19 9,17.8 10.5,17.8C12,17.8 13.2,19 13.2,20.5V22H17A2,2 0 0,0 19,20V16H20.5A2.5,2.5 0 0,0 23,13.5A2.5,2.5 0 0,0 20.5,11Z";
        public const string Info = "M13,9H11V7H13M13,17H11V11H13M12,2A10,10 0 0,0 2,12A10,10 0 0,0 12,22A10,10 0 0,0 22,12A10,10 0 0,0 12,2Z";
        public const string Check = "M21,7L9,19L3.5,13.5L4.91,12.09L9,16.17L19.59,5.59L21,7Z";
        public const string Close = "M19,6.41L17.59,5L12,10.59L6.41,5L5,6.41L10.59,12L5,17.59L6.41,19L12,13.41L17.59,19L19,17.59L13.41,12L19,6.41Z";
        public const string Video = "M17,10.5V7A1,1 0 0,0 16,6H4A1,1 0 0,0 3,7V17A1,1 0 0,0 4,18H16A1,1 0 0,0 17,17V13.5L21,17.5V6.5L17,10.5Z";
        public const string Music = "M12,3V13.55C11.41,13.21 10.73,13 10,13A4,4 0 0,0 6,17A4,4 0 0,0 10,21A4,4 0 0,0 14,17V7H18V3H12Z";
        public const string File = "M13,9V3.5L18.5,9M6,2C4.89,2 4,2.89 4,4V20A2,2 0 0,0 6,22H18A2,2 0 0,0 20,20V8L14,2H6Z";
        public const string List = "M3,4H7V8H3V4M9,5V7H21V5H9M3,10H7V14H3V10M9,11V13H21V11H9M3,16H7V20H3V16M9,17V19H21V17H9";
        public const string Clock = "M12,20A8,8 0 0,0 20,12A8,8 0 0,0 12,4A8,8 0 0,0 4,12A8,8 0 0,0 12,20M12,2A10,10 0 0,1 22,12A10,10 0 0,1 12,22C6.47,22 2,17.5 2,12A10,10 0 0,1 12,2M12.5,7V12.25L17,14.92L16.25,16.15L11,13V7H12.5Z";
        public const string Refresh = "M17.65,6.35C16.2,4.9 14.21,4 12,4A8,8 0 0,0 4,12A8,8 0 0,0 12,20C15.73,20 18.84,17.45 19.73,14H17.65C16.83,16.33 14.61,18 12,18A6,6 0 0,1 6,12A6,6 0 0,1 12,6C13.66,6 15.14,6.69 16.22,7.78L13,11H20V4L17.65,6.35Z";
        public const string Warning = "M13,14H11V10H13M13,18H11V16H13M1,21H23L12,2L1,21Z";
    }

    public static Control Icon(string data, double size = 16, IBrush? fill = null) => new PathIcon
    {
        Data = Geometry.Parse(data), Width = size, Height = size, Foreground = fill ?? Ink,
    };

    public static TextBlock Text(string s, double size = 13, IBrush? fg = null, bool bold = false, bool wrap = false) => new()
    {
        Text = s, FontSize = size, Foreground = fg ?? Ink, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Text that is always left-to-right (links, paths, file names in Latin letters).</summary>
    public static TextBlock Ltr(string s, double size = 13, IBrush? fg = null, bool bold = false)
    {
        var t = Text(s, size, fg, bold);
        t.FlowDirection = FlowDirection.LeftToRight;
        return t;
    }

    public static TextBlock Label(string s)
    {
        var t = Text(s, 12.5, Muted);
        t.Margin = new Thickness(0, 12, 0, 5);
        return t;
    }

    public static Button Button(string text, string? icon = null, bool primary = false, Action? click = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        if (icon is not null) content.Children.Add(Icon(icon, 14, primary ? OnAccent : Ink));
        if (text.Length > 0) content.Children.Add(Text(text, 13, primary ? OnAccent : Ink, bold: primary));
        var b = new Button
        {
            Content = content, Padding = new Thickness(14, 7), CornerRadius = new CornerRadius(8),
            Background = primary ? Accent : Card, BorderBrush = primary ? Accent : Line, BorderThickness = new Thickness(1),
        };
        if (click is not null) b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A toolbar button: an icon above a short label.</summary>
    public static Button Tool(string text, string icon, Action click, IBrush? color = null)
    {
        var s = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center };
        var i = Icon(icon, 20, color ?? Ink);
        i.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(i);
        var t = Text(text, 11, Muted);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        s.Children.Add(t);
        var b = new Button { Content = s, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(10, 6), MinWidth = 66, CornerRadius = new CornerRadius(8) };
        b.Click += (_, _) => click();
        return b;
    }

    public static TextBox Input(string text = "", bool ltr = false) => new()
    {
        Text = text, Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(8), Background = Card, BorderBrush = Line,
        Foreground = Ink, FlowDirection = ltr || L.Lang == "en" ? FlowDirection.LeftToRight : FlowDirection.RightToLeft,
    };

    public static CheckBox Check(string text, bool value) => new() { Content = Text(text, 13, wrap: true), IsChecked = value };

    public static Border CardBox(Control child, double pad = 14) => new()
    {
        Child = child, Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(pad),
    };

    public static Bitmap AppIcon()
    {
        using var s = typeof(Look).Assembly.GetManifestResourceStream("icon.png")!;
        return new Bitmap(s);
    }

    public static Image Logo(double size) => new() { Source = AppIcon(), Width = size, Height = size };

    public static WindowIcon WindowIcon()
    {
        using var s = typeof(Look).Assembly.GetManifestResourceStream("icon.png")!;
        return new WindowIcon(s);
    }

    /// <summary>The usual setup of every window: title, size, dark look, right-to-left in Arabic.</summary>
    public static void Setup(Window w, string title, double width, double height)
    {
        w.Title = title;
        w.Width = width;
        w.Height = height;
        w.Background = Bg;
        w.Icon = WindowIcon();
        w.FlowDirection = L.Lang == "en" ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.FontFamily = Font;
        w.RequestedThemeVariant = IsDark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        if (IsGlass && !Snapshot) w.TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.None];
    }

    public static readonly FontFamily Font = new("SF Arabic, Geeza Pro, .AppleSystemUIFont, Helvetica Neue, Arial");

    // ---------------------------------------------------------------- the Mac

    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo("open") { ArgumentList = { target }, UseShellExecute = false }); }
        catch (Exception e) { Log.Write($"open {target}: {e.Message}"); }
    }

    public static void ShowInFinder(string file)
    {
        try
        {
            if (File.Exists(file)) Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", file }, UseShellExecute = false });
            else Open(Directory.Exists(file) ? file : System.IO.Path.GetDirectoryName(file) ?? file);
        }
        catch (Exception e) { Log.Write($"finder {file}: {e.Message}"); }
    }

    /// <summary>A notification in the corner of the screen.</summary>
    public static void Notify(string title, string text)
    {
        if (!OperatingSystem.IsMacOS()) return;
        static string Q(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        try
        {
            Process.Start(new ProcessStartInfo("osascript")
            {
                ArgumentList = { "-e", $"display notification \"{Q(text)}\" with title \"{Q(title)}\"" }, UseShellExecute = false, CreateNoWindow = true,
            });
        }
        catch (Exception e) { Log.Write($"notify: {e.Message}"); }
    }

    public static async Task<string?> PickFolder(Window owner, string title)
    {
        var r = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return r.Count > 0 ? r[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> PickFile(Window owner, string title, string typeName, params string[] patterns)
    {
        var r = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false, FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = patterns }],
        });
        return r.Count > 0 ? r[0].TryGetLocalPath() : null;
    }

    public static async Task SetClipboard(Window w, string text)
    {
        try { if (TopLevel.GetTopLevel(w)?.Clipboard is { } c) await c.SetTextAsync(text); } catch (Exception) { }
    }

    public static async Task<string> GetClipboard(Window w)
    {
        try { return TopLevel.GetTopLevel(w)?.Clipboard is { } c ? await c.GetTextAsync() ?? "" : ""; } catch (Exception) { return ""; }
    }

    /// <summary>A small message with buttons; returns the index of the button pressed (-1 when closed).</summary>
    public static async Task<int> Ask(Window owner, string title, string text, params string[] buttons)
    {
        var w = new Window();
        Setup(w, title, 460, 220);
        w.SizeToContent = SizeToContent.Height;
        w.CanResize = false;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var result = -1;
        var root = new StackPanel { Margin = new Thickness(22), Spacing = 14 };
        root.Children.Add(Text(title, 15, bold: true));
        root.Children.Add(Text(text, 13, wrap: true));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        for (var i = 0; i < buttons.Length; i++)
        {
            var n = i;
            row.Children.Add(Button(buttons[i], primary: i == 0, click: () => { result = n; w.Close(); }));
        }
        root.Children.Add(row);
        w.Content = root;
        await w.ShowDialog(owner);
        return result;
    }

    public static Task Message(Window owner, string title, string text) => Ask(owner, title, text, L.T("حسناً"));

    public static Border Separator() => new() { Height = 1, Background = Line, Margin = new Thickness(0, 6) };

    public static Rectangle Dot(IBrush color) => new() { Width = 8, Height = 8, RadiusX = 4, RadiusY = 4, Fill = color, VerticalAlignment = VerticalAlignment.Center };
}
