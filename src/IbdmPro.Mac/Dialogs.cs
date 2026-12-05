using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace IbdmPro.Mac;

public static class Dialogs
{
    /// <summary>Asks for one line of text; null when cancelled.</summary>
    public static async Task<string?> AskText(Window owner, string title, string label, string value)
    {
        var w = new Window();
        Look.Setup(w, title, 420, 180);
        w.SizeToContent = SizeToContent.Height;
        w.CanResize = false;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        string? result = null;
        var input = Look.Input(value);
        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Look.Label(label));
        root.Children.Add(input);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        var ok = Look.Button(L.T("حفظ"), primary: true, click: () => { result = input.Text; w.Close(); });
        ok.IsDefault = true;
        var cancel = Look.Button(L.T("إلغاء"), click: w.Close);
        cancel.IsCancel = true;
        row.Children.Add(ok);
        row.Children.Add(cancel);
        root.Children.Add(row);
        w.Content = root;
        w.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        await w.ShowDialog(owner);
        return result;
    }
}

/// <summary>"إضافة رابط": paste any link — a file, or a page with a video (YouTube, Instagram, Facebook…).</summary>
public static class AddUrlDialog
{
    public static async Task<string?> Ask(Window owner, bool video = false)
    {
        var w = new Window();
        Look.Setup(w, video ? L.T("تحميل فيديو") : L.T("إضافة رابط"), 560, 220);
        w.SizeToContent = SizeToContent.Height;
        w.CanResize = false;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        string? result = null;
        var input = Look.Input(ltr: true);
        var clip = (await Look.GetClipboard(owner)).Trim();
        if ((Uri.TryCreate(clip, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http")) || Torrents.IsMagnet(clip)) input.Text = clip;

        var root = new StackPanel { Margin = new Thickness(22) };
        root.Children.Add(Look.Text(video ? L.T("تحميل فيديو من رابط") : L.T("إضافة رابط تحميل"), 16, bold: true));
        root.Children.Add(Look.Text(video
            ? L.T("الصق رابط صفحة فيها فيديو أو رابط ملف — يبحث البرنامج عن الفيديو والجودات المتوفرة داخل الرابط.")
            : L.T("الصق رابط أي ملف (برنامج، ملف مضغوط، مستند، صورة، صوت، فيديو…)، أو رابط صفحة فيها فيديو (يوتيوب، انستغرام، فيسبوك، تيك توك…)"), 12, Look.Muted, wrap: true));
        input.Margin = new Thickness(0, 14, 0, 16);
        root.Children.Add(input);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var ok = Look.Button(video ? L.T("بحث عن الفيديو") : L.T("متابعة"), Look.Icons.Download, true, () =>
        {
            var t = (input.Text ?? "").Trim();
            if (!t.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !Torrents.IsMagnet(t)) t = "https://" + t;
            if (Uri.TryCreate(t, UriKind.Absolute, out _)) { result = t; w.Close(); }
            else input.Focus();
        });
        ok.IsDefault = true;
        var cancel = Look.Button(L.T("إلغاء"), click: w.Close);
        cancel.IsCancel = true;
        row.Children.Add(ok);
        row.Children.Add(cancel);
        root.Children.Add(row);
        w.Content = root;
        w.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        if (owner.IsVisible) await w.ShowDialog(owner);
        else { var done = new TaskCompletionSource(); w.Closed += (_, _) => done.TrySetResult(); w.Show(); await done.Task; }
        return result;
    }
}

/// <summary>How to add the browser extension on a Mac: Chrome, Edge, Brave, Opera, Vivaldi (load the extension
/// folder), Safari (the "IBRA Download Manager" Safari extension that comes with the app) and Firefox.</summary>
public static class ExtensionGuide
{
    public static void Show(Window owner) => _ = Build().ShowDialog(owner);

    public sealed record MacBrowser(string Name, string App, string ExtensionsPage);

    public static List<MacBrowser> Installed()
    {
        var all = new List<MacBrowser>
        {
            new("Chrome", "Google Chrome", "chrome://extensions"),
            new("Edge", "Microsoft Edge", "edge://extensions"),
            new("Brave", "Brave Browser", "brave://extensions"),
            new("Opera", "Opera", "opera://extensions"),
            new("Vivaldi", "Vivaldi", "vivaldi://extensions"),
        };
        return all.Where(b => Directory.Exists($"/Applications/{b.App}.app") || Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", b.App + ".app"))).ToList();
    }

    public static Window Build()
    {
        var w = new Window();
        Look.Setup(w, L.T("تثبيت إضافة المتصفح"), 660, 720);
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(24), Spacing = 4 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        head.Children.Add(Look.Logo(44));
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Look.Text(L.T("إضافة IBDM Pro للمتصفح"), 17, bold: true));
        titles.Children.Add(Look.Text(L.T("حتى يلتقط البرنامج أي تحميل من أي موقع بدل المتصفح"), 12, Look.Muted));
        head.Children.Add(titles);
        root.Children.Add(head);

        // ---- Safari ----
        var safari = new StackPanel { Spacing = 4 };
        safari.Children.Add(Look.Text("Safari", 15, Look.Gold, bold: true));
        string[] sSteps =
        [
            L.T("اضغط «تفعيل إضافة Safari» — يفتح تطبيق الإضافة اللي ينزل ويا البرنامج، وبعدها إعدادات Safari."),
            L.T("إذا ما ظهرت الإضافة: Safari ← الإعدادات ← متقدم ← فعّل «إظهار ميزات مطوّري الويب»، وبعدها من قائمة «تطوير» فعّل «السماح بالإضافات غير الموقّعة»."),
            L.T("Safari ← الإعدادات ← الإضافات: أشّر على IBRA Download Manager واسمح لها تشتغل على كل المواقع."),
        ];
        for (var i = 0; i < sSteps.Length; i++) safari.Children.Add(Look.Text($"{i + 1}. {sSteps[i]}", 12.5, wrap: true));
        safari.Children.Add(Look.Text(L.T("ملاحظة: Safari يطفي «السماح بالإضافات غير الموقّعة» كل ما يتسكّر، فإذا اختفت الإضافة فعّل الخيار مرة ثانية."), 11.5, Look.Muted, wrap: true));
        var sButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var enable = Look.Button(L.T("تفعيل إضافة Safari"), Look.Icons.Puzzle, true, () =>
        {
            var app = Path.Combine(MacApp.BundleResources ?? AppContext.BaseDirectory, "IBRA Download Manager Extension.app");
            if (Directory.Exists(app)) Look.Open(app);
            Look.Open("x-apple.systempreferences:com.apple.Safari-Extensions-Preferences");
        });
        enable.Margin = new Thickness(0, 0, 8, 0);
        sButtons.Children.Add(enable);
        sButtons.Children.Add(Look.Button(L.T("فتح Safari"), Look.Icons.Link, click: () => Process.Start("open", "-a Safari")));
        safari.Children.Add(sButtons);
        var sCard = Look.CardBox(safari);
        sCard.Margin = new Thickness(0, 16, 0, 0);
        root.Children.Add(sCard);

        // ---- Chrome-family ----
        var found = Installed();
        var chrome = new StackPanel { Spacing = 4 };
        chrome.Children.Add(Look.Text("Chrome · Edge · Brave · Opera · Vivaldi", 15, Look.Gold, bold: true));
        string[] steps =
        [
            L.T("اضغط «فتح مجلد الإضافة» بالأسفل وخلي النافذة مفتوحة."),
            L.T("اضغط «فتح صفحة الإضافات» لمتصفحك (Chrome، Edge، Brave، Opera، Vivaldi)."),
            L.T("شغّل «وضع المطوّر / Developer mode»: بأعلى الصفحة في Chrome و Brave و Opera و Vivaldi، وبالقائمة الجانبية ☰ في Edge."),
            L.T("اضغط «تحميل إضافة غير مُجمَّعة / Load unpacked» واختر مجلد extension."),
            L.T("ثبّت أيقونة IBDM Pro بشريط المتصفح — وخلص! جرّب تحمّل أي ملف."),
        ];
        for (var i = 0; i < steps.Length; i++)
        {
            var r = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var n = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Look.AccentSoft, Child = Look.Text((i + 1).ToString(), 13, Look.Accent, bold: true) };
            ((TextBlock)n.Child).HorizontalAlignment = HorizontalAlignment.Center;
            DockPanel.SetDock(n, Dock.Left);
            r.Children.Add(n);
            var t = Look.Text(steps[i], 13, wrap: true);
            t.Margin = new Thickness(12, 0, 0, 0);
            r.Children.Add(t);
            chrome.Children.Add(r);
        }
        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        void Add(string text, string icon, bool primary, Action a)
        {
            var b = Look.Button(text, icon, primary, a);
            b.Margin = new Thickness(0, 0, 8, 8);
            buttons.Children.Add(b);
        }
        Add(L.T("فتح مجلد الإضافة"), Look.Icons.Folder, true, OpenExtensionFolder);
        foreach (var b in found.Count > 0 ? found : [new("Chrome", "Google Chrome", "chrome://extensions")])
        {
            var browser = b;
            Add(L.F("فتح صفحة الإضافات — {0}", b.Name), Look.Icons.Link, false, () => OpenBrowser(w, browser));
        }
        if (found.Count == 0) chrome.Children.Add(Look.Text(L.T("لم أجد Chrome أو Edge أو Brave أو Vivaldi أو Opera على الجهاز."), 12.5, Look.Red));
        chrome.Children.Add(buttons);
        chrome.Children.Add(Look.Text(L.T("عناوين صفحات الإضافات: chrome://extensions — edge://extensions — brave://extensions — opera://extensions — vivaldi://extensions"), 11.5, Look.Muted, wrap: true));
        var cCard = Look.CardBox(chrome);
        cCard.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(cCard);

        // ---- Firefox ----
        var ff = new StackPanel { Spacing = 4 };
        ff.Children.Add(Look.Text("Firefox", 15, Look.Gold, bold: true));
        string[] ffSteps =
        [
            L.T("اضغط «فتح فايرفوكس» — يفتح صفحة about:debugging (العنوان منسوخ، إذا ما انفتحت الصق العنوان بشريط العنوان)."),
            L.T("اضغط «تحميل إضافة مؤقتة / Load Temporary Add-on…»."),
            L.T("اختر ملف manifest.json من مجلد extension-firefox (زر «فتح مجلد إضافة فايرفوكس»)."),
        ];
        for (var i = 0; i < ffSteps.Length; i++) ff.Children.Add(Look.Text($"{i + 1}. {ffSteps[i]}", 12.5, wrap: true));
        ff.Children.Add(Look.Text(L.T("ملاحظة: فايرفوكس يشيل الإضافة المؤقتة عند إغلاقه. للتنصيب الدائم لازم توقيع الإضافة من موقع موزيلا addons.mozilla.org (مجاني)، أو استخدام Firefox Developer Edition."), 11.5, Look.Muted, wrap: true));
        var ffButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var ffInstalled = Directory.Exists("/Applications/Firefox.app");
        var openFf = Look.Button(L.T("فتح فايرفوكس"), Look.Icons.Link, click: async () =>
        {
            await Look.SetClipboard(w, "about:debugging#/runtime/this-firefox");
            Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-a", "Firefox", "about:debugging#/runtime/this-firefox" }, UseShellExecute = false });
        });
        openFf.IsEnabled = ffInstalled;
        openFf.Margin = new Thickness(0, 0, 8, 0);
        ffButtons.Children.Add(openFf);
        ffButtons.Children.Add(Look.Button(L.T("فتح مجلد إضافة فايرفوكس"), Look.Icons.Folder, click: () =>
        {
            var dir = Path.Combine(Path.GetDirectoryName(Paths.ExtensionDir.TrimEnd('/'))!, "extension-firefox");
            if (Directory.Exists(dir)) Look.Open(dir); else _ = Look.Message(w, L.T("مجلد الإضافة غير موجود"), dir);
        }));
        if (!ffInstalled) ff.Children.Add(Look.Text(L.T("فايرفوكس غير مثبت على هذا الجهاز."), 12, Look.Muted));
        ff.Children.Add(ffButtons);
        var ffCard = Look.CardBox(ff);
        ffCard.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(ffCard);

        var note = Look.Text(L.T("بعد كل تحديث للبرنامج اضغط زر التحديث ⟳ على بطاقة الإضافة بصفحة الإضافات.\nإذا كان البرنامج مسكّر، المتصفح يحمّل بشكل عادي — لذلك خليه يشتغل مع بدء تشغيل الماك."), 12, Look.Muted, wrap: true);
        note.Margin = new Thickness(0, 10, 0, 10);
        root.Children.Add(note);
        var close = Look.Button(L.T("تم"), click: w.Close);
        close.IsCancel = true;
        root.Children.Add(close);
        w.Content = new ScrollViewer { Content = root };
        return w;
    }

    public static void OpenExtensionFolder()
    {
        var dir = Paths.ExtensionDir;
        if (Directory.Exists(dir)) Look.Open(dir);
    }

    /// <summary>Opens the browser on its extensions page (the address is also copied, for browsers that refuse it).</summary>
    private static async void OpenBrowser(Window w, MacBrowser b)
    {
        await Look.SetClipboard(w, b.ExtensionsPage);
        try
        {
            var exe = $"/Applications/{b.App}.app/Contents/MacOS/{b.App}";
            if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { ArgumentList = { b.ExtensionsPage }, UseShellExecute = false });
            else Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-a", b.App }, UseShellExecute = false });
        }
        catch (Exception)
        {
            await Look.Message(w, L.T("تعذر فتح المتصفح"), L.F("افتح المتصفح والصق هذا العنوان (تم نسخه):\n{0}", b.ExtensionsPage));
        }
    }
}

public static class AboutWindow
{
    public static void Show(Window owner) => _ = Build().ShowDialog(owner);

    public static Window Build()
    {
        var w = new Window();
        Look.Setup(w, MacApp.ProductName, 460, 560);
        w.SizeToContent = SizeToContent.Height;
        w.CanResize = false;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(28), HorizontalAlignment = HorizontalAlignment.Center, Spacing = 4 };
        var logo = Look.Logo(96);
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        root.Children.Add(logo);
        var name = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Center };
        name.Children.Add(Look.Text("IBRA Download", 24, bold: true));
        name.Children.Add(Look.Text(" Manager", 24, Look.Gold, bold: true));
        root.Children.Add(name);
        TextBlock Center(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; return t; }
        root.Children.Add(Center(Look.Text(L.T("الإصدار ") + MacApp.Version + " — macOS", 13, Look.Muted)));
        var about = Center(Look.Text(L.T("مدير تحميل لكل أنواع الملفات — برامج، ملفات مضغوطة، مستندات، صور، صوت وفيديو. يلتقط التحميلات من المتصفح، يقسّم الملف على عدة اتصالات ليحمّل أسرع، ويكمّل التحميل المتقطع — ومن مواقع الفيديو يحمّل بالجودة اللي تختارها"), 13, wrap: true));
        about.MaxWidth = 400;
        about.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(about);
        var credit = new StackPanel();
        credit.Children.Add(Center(Look.Text(L.T("برمجة و تطوير"), 13, Look.Muted)));
        credit.Children.Add(Center(Look.Text(L.T("ابراهيم الخزرجي"), 20, Look.Gold, bold: true)));
        var card = Look.CardBox(credit);
        card.Margin = new Thickness(0, 16, 0, 12);
        root.Children.Add(card);
        Button Link(string text, string url)
        {
            var b = new Button { Content = Look.Text(text, 13, Look.Gold), Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            b.Click += (_, _) => Look.Open(url);
            return b;
        }
        root.Children.Add(Link(L.T("موقع البرامج: ibraprogram.netlify.app"), Updater.Page));
        root.Children.Add(Link(L.T("قناة البرامج على تيليكرام: t.me/ibraprogram"), "https://t.me/ibraprogram"));
        root.Children.Add(Link(L.T("تيك توك: ibraprogram"), "https://www.tiktok.com/@ibraprogram"));
        root.Children.Add(Center(Look.Text(L.T("للطلبات البرمجية: 07818814000"), 13)));
        var upd = Look.Button(L.T("البحث عن أحدث إصدار"), Look.Icons.Refresh, true, () => Updater.ShowWindow(w));
        upd.HorizontalAlignment = HorizontalAlignment.Center;
        upd.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(upd);
        var ok = Look.Button(L.T("إغلاق"), click: w.Close);
        ok.IsCancel = true;
        ok.HorizontalAlignment = HorizontalAlignment.Center;
        root.Children.Add(ok);
        w.Content = root;
        return w;
    }
}

public static class PropertiesWindow
{
    public static void Show(Window owner, DownloadItem item) => _ = Build(item).ShowDialog(owner);

    public static Window Build(DownloadItem item)
    {
        var w = new Window();
        Look.Setup(w, L.T("خصائص"), 620, 520);
        w.SizeToContent = SizeToContent.Height;
        w.CanResize = false;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(22, 18) };
        var title = Look.Text(item.FileName, 15, bold: true, wrap: true);
        title.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(title);
        void Field(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            root.Children.Add(Look.Label(label));
            var row = new DockPanel();
            var copy = Look.Button(L.T("نسخ"), Look.Icons.Link, click: () => _ = Look.SetClipboard(w, value));
            copy.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(copy, Dock.Right);
            row.Children.Add(copy);
            var shown = value;
            if (value.StartsWith("http", StringComparison.OrdinalIgnoreCase)) try { shown = Uri.UnescapeDataString(value); } catch (Exception) { }
            var box = Look.Input(shown, ltr: true);
            box.IsReadOnly = true;
            row.Children.Add(box);
            root.Children.Add(row);
        }
        Field(L.T("رابط التحميل"), item.Url);
        if (item.PageUrl != item.Url) Field(L.T("صفحة التحميل"), item.PageUrl);
        if (item.Request?.Referrer is { } r && r != item.PageUrl && r != item.Url) Field(L.T("المُحيل (Referrer)"), r);
        Field(L.T("مكان الحفظ"), item.FullPath);
        var facts = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        void Fact(string k, string v) { if (v.Length > 0) facts.Children.Add(Look.Text($"{k}: {v}", 12.5, Look.Muted)); }
        Fact(L.T("الحجم"), item.TotalBytes > 0 ? Fmt.Size(item.TotalBytes) : "");
        Fact(L.T("الحالة"), item.StatusText);
        Fact(L.T("النوع"), L.T(item.Category));
        Fact(L.T("قائمة الانتظار"), item.QueueName);
        Fact(L.T("أضيف"), item.Added.ToString("yyyy/MM/dd HH:mm"));
        if (item.Finished is { } f) Fact(L.T("اكتمل"), f.ToString("yyyy/MM/dd HH:mm"));
        root.Children.Add(facts);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(Look.Button(L.T("فتح المجلد"), Look.Icons.Folder, click: () => Look.ShowInFinder(item.FullPath)));
        var close = Look.Button(L.T("إغلاق"), primary: true, click: w.Close);
        close.IsCancel = true;
        buttons.Children.Add(close);
        root.Children.Add(buttons);
        w.Content = root;
        return w;
    }
}
