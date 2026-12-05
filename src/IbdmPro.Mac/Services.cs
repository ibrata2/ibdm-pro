using System.Diagnostics;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace IbdmPro.Mac;

/// <summary>Messages from the developer: checked now and then, a new one shows as a notification,
/// and all of them are listed in «الرسائل».</summary>
public static class MessageCenter
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    public static List<AppMessage> Latest { get; private set; } = [];
    public static void SetForPreview(List<AppMessage> list) => Latest = list;

    public static async Task RunInBackground()
    {
        Latest = MessageFeed.Current(MessageFeed.Cached(), L.Lang, DateTime.UtcNow);
        await Task.Delay(TimeSpan.FromSeconds(15));
        while (true)
        {
            try { await CheckOnce(); }
            catch (Exception e) { Log.Write($"messages: {e.Message}"); }
            await Task.Delay(TimeSpan.FromMinutes(30));
        }
    }

    private static async Task CheckOnce()
    {
        var all = await MessageFeed.FetchAsync(Http);
        var current = MessageFeed.Current(all, L.Lang, DateTime.UtcNow);
        Latest = current;
        await Dispatcher.UIThread.InvokeAsync(() => MacApp.Instance.Main?.RefreshAd());
        if (MessageFeed.FirstRun)
            MessageFeed.MarkSeen(current.Where(m => m.When < DateTime.UtcNow.AddDays(-7)).Select(m => m.Id).Append("_first_run"));
        foreach (var m in MessageFeed.Unseen(current))
        {
            MessageFeed.MarkSeen([m.Id]);
            await Dispatcher.UIThread.InvokeAsync(() => Show(m));
            await Task.Delay(TimeSpan.FromSeconds(9));
        }
    }

    private static void Show(AppMessage m)
    {
        var title = m.Kind == "app" ? (m.Title.Length > 0 ? L.F("برنامج جديد: {0}", m.Title) : L.T("برنامج جديد على قناة البرامج"))
            : m.Title.Length > 0 ? m.Title : L.F("رسالة من {0}", MacApp.ProductName);
        var text = m.Text.Length > 0 ? m.Text : title;
        MacApp.Instance.Notify(title, text);
        MacApp.Instance.Tray?.SetUnread(true);
    }
}

public static class MessagesWindow
{
    public static void Show(Window? owner)
    {
        MacApp.Instance.Tray?.SetUnread(false);
        var w = Build(MessageCenter.Latest.Count > 0 ? MessageCenter.Latest : MessageFeed.Current(MessageFeed.Cached(), L.Lang, DateTime.UtcNow));
        if (owner is { IsVisible: true }) _ = w.ShowDialog(owner); else w.Show();
    }

    public static Window Build(List<AppMessage> list)
    {
        var w = new Window();
        Look.Setup(w, L.T("الرسائل"), 520, 560);
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        var head = Look.Text(L.T("رسائل وإعلانات من المطوّر"), 16, Look.Ink, bold: true);
        head.Margin = new Thickness(0, 0, 0, 12);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        var close = Look.Button(L.T("إغلاق"), click: w.Close);
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Left;
        close.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);

        var items = new StackPanel { Spacing = 10 };
        if (list.Count == 0) items.Children.Add(Look.Text(L.T("لا توجد رسائل حالياً."), 13, Look.Muted));
        foreach (var m in list)
        {
            var card = new StackPanel();
            var top = new DockPanel();
            if (m.When != DateTime.MinValue)
            {
                var date = Look.Ltr(m.When.ToLocalTime().ToString("yyyy/MM/dd"), 11.5, Look.Muted);
                DockPanel.SetDock(date, Dock.Right);
                top.Children.Add(date);
            }
            top.Children.Add(Look.Text(m.Title.Length > 0 ? m.Title : L.T("رسالة"), 14, Look.Ink, bold: true, wrap: true));
            card.Children.Add(top);
            if (m.Text.Length > 0)
            {
                var body = Look.Text(m.Text, 13, Look.Ink, wrap: true);
                body.Margin = new Thickness(0, 6, 0, 0);
                card.Children.Add(body);
            }
            if (m.HasLink)
            {
                var url = m.Url!;
                var open = Look.Button(L.T("فتح الرابط"), Look.Icons.Link, true, () => Look.Open(url));
                open.HorizontalAlignment = HorizontalAlignment.Left;
                open.Margin = new Thickness(0, 10, 0, 0);
                card.Children.Add(open);
            }
            items.Children.Add(Look.CardBox(card));
        }
        root.Children.Add(new ScrollViewer { Content = items });
        w.Content = root;
        return w;
    }
}

/// <summary>Keeps the side bar's slide show up to date with the newest programs and games on IBRA STORE.</summary>
public static class StoreCenter
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    public static List<StoreApp> Latest { get; private set; } = [];
    public static void SetForPreview(List<StoreApp> list) => Latest = list;

    public static async Task RunInBackground()
    {
        Latest = StoreFeed.Cached(L.Lang);
        if (Latest.Count > 0) Refresh();
        await Task.Delay(TimeSpan.FromSeconds(5));
        while (true)
        {
            try
            {
                var list = await StoreFeed.FetchAsync(Http, L.Lang);
                if (list.Count > 0) { Latest = list; Refresh(); }
            }
            catch (Exception e) { Log.Write($"store: {e.Message}"); }
            await Task.Delay(TimeSpan.FromHours(1));
        }
    }

    private static void Refresh() => Dispatcher.UIThread.Post(() => MacApp.Instance.Main?.RefreshAd());
}

/// <summary>Starts queues at their scheduled time, and when a queue that has a "when done" action finishes,
/// shuts the Mac down / puts it to sleep / closes the app (after a countdown that can be cancelled).</summary>
public static class Scheduler
{
    private static readonly HashSet<string> Busy = [];
    private static DispatcherTimer? _timer;

    public static void Start()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private static void Tick()
    {
        var app = MacApp.Instance;
        var s = Settings.Current;
        var now = DateTime.Now;
        var changed = false;
        foreach (var q in s.Queues.ToList())
        {
            if (q.IsDue(now))
            {
                q.MarkScheduledRun(now);
                changed = true;
                app.Manager.SetQueueRunning(q.Name, true);
                Log.Write($"schedule: queue {q.Name} started");
                app.Notify(L.T("بدأت قائمة الانتظار حسب الجدولة"), q.Name);
            }
            if (q.WhenDone is "none" or "" || !q.IsRunning) { Busy.Remove(q.Name); continue; }
            var working = app.Manager.Items.Any(i => i.QueueName == q.Name && (i.IsActive || i.Status == DownloadStatus.Queued));
            if (working) Busy.Add(q.Name);
            else if (Busy.Remove(q.Name)) _ = WhenDone(q);
        }
        if (changed) s.Save();
    }

    private static async Task WhenDone(Settings.DownloadQueue q)
    {
        var app = MacApp.Instance;
        Log.Write($"schedule: queue {q.Name} finished, action {q.WhenDone}");
        app.Manager.Save();
        if (q.WhenDone == "exit") { app.Quit(); return; }
        var what = q.WhenDone == "sleep" ? L.T("وضع السكون") : L.T("إطفاء الحاسبة");
        if (!await Countdown.Ask(L.F("اكتملت قائمة «{0}». {1} بعد:", q.Name, what), 60)) return;
        try
        {
            if (q.WhenDone == "shutdown") Process.Start("osascript", ["-e", "tell application \"System Events\" to shut down"]);
            else if (q.WhenDone == "sleep") Process.Start("pmset", ["sleepnow"]);
        }
        catch (Exception e) { Log.Write($"when done: {e.Message}"); }
    }
}

/// <summary>"The computer shuts down in 60 seconds" with a Cancel button. True if the time ran out.</summary>
public static class Countdown
{
    public static Task<bool> Ask(string message, int seconds)
    {
        var w = new Window { CanResize = false, SizeToContent = SizeToContent.Height, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        Look.Setup(w, MacApp.ProductName, 440, 220);
        var done = new TaskCompletionSource<bool>();
        var left = seconds;
        var go = false;
        var root = new StackPanel { Margin = new Thickness(22) };
        root.Children.Add(Look.Text(message, 14, Look.Ink, bold: true, wrap: true));
        var count = Look.Text(L.F("{0} ثانية", left), 28, Look.Gold, bold: true);
        count.Margin = new Thickness(0, 10, 0, 14);
        root.Children.Add(count);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(Look.Button(L.T("الآن"), primary: true, click: () => { go = true; w.Close(); }));
        var cancel = Look.Button(L.T("إلغاء"), click: w.Close);
        cancel.IsCancel = true;
        cancel.IsDefault = true;
        row.Children.Add(cancel);
        root.Children.Add(row);
        w.Content = root;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            left--;
            count.Text = L.F("{0} ثانية", left);
            if (left <= 0) { go = true; w.Close(); }
        };
        w.Opened += (_, _) => timer.Start();
        w.Closed += (_, _) => { timer.Stop(); done.TrySetResult(go); };
        w.Show();
        return done.Task;
    }
}

/// <summary>"Schedule…" for one queue: start time, once or every day, and what to do when it is done.</summary>
public static class ScheduleWindow
{
    public static void Show(Window owner, string queueName)
    {
        var q = Settings.Current.Queues.FirstOrDefault(x => x.Name == queueName);
        if (q is not null) _ = Build(q).ShowDialog(owner);
    }

    public static Window Build(Settings.DownloadQueue q)
    {
        var w = new Window();
        Look.Setup(w, L.F("جدولة قائمة «{0}»", q.Name), 460, 420);
        w.SizeToContent = SizeToContent.Height;
        w.CanResize = false;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(Look.Text(L.F("جدولة قائمة «{0}»", q.Name), 16, Look.Ink, bold: true));

        var enable = Look.Check(L.T("بدء القائمة تلقائياً في الساعة:"), q.ScheduleEnabled);
        enable.Margin = new Thickness(0, 14, 0, 6);
        root.Children.Add(enable);
        TimeSpan.TryParse(q.StartTime, System.Globalization.CultureInfo.InvariantCulture, out var at);
        var hour = new ComboBox { Width = 76, ItemsSource = Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToList(), SelectedIndex = at.Hours };
        var minute = new ComboBox { Width = 76, ItemsSource = Enumerable.Range(0, 12).Select(m => (m * 5).ToString("00")).ToList(), SelectedIndex = Math.Clamp(at.Minutes / 5, 0, 11) };
        var time = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Spacing = 6 };
        time.Children.Add(hour);
        var colon = Look.Text(":", 16, Look.Ink, bold: true);
        colon.VerticalAlignment = VerticalAlignment.Center;
        time.Children.Add(colon);
        time.Children.Add(minute);
        root.Children.Add(time);

        var once = new RadioButton { Content = L.T("مرة واحدة"), GroupName = "repeat", IsChecked = !q.Daily, Margin = new Thickness(0, 10, 0, 0) };
        var daily = new RadioButton { Content = L.T("كل يوم"), GroupName = "repeat", IsChecked = q.Daily, Margin = new Thickness(0, 4, 0, 0) };
        root.Children.Add(once);
        root.Children.Add(daily);

        root.Children.Add(Look.Label(L.T("عند انتهاء القائمة")));
        var actions = new (string Key, string Text)[] { ("none", L.T("بدون إجراء")), ("shutdown", L.T("إطفاء الحاسبة")), ("sleep", L.T("وضع السكون")), ("exit", L.T("إغلاق البرنامج")) };
        var whenDone = new ComboBox { ItemsSource = actions.Select(a => a.Text).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(actions, a => a.Key == q.WhenDone)), MinWidth = 200 };
        root.Children.Add(whenDone);
        var note = Look.Text(L.T("قبل إطفاء الحاسبة أو السكون يظهر عد تنازلي لمدة دقيقة يمكنك إلغاؤه."), 11.5, Look.Muted, wrap: true);
        note.Margin = new Thickness(0, 6, 0, 0);
        root.Children.Add(note);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 18, 0, 0) };
        var save = Look.Button(L.T("حفظ"), Look.Icons.Check, true, () =>
        {
            q.ScheduleEnabled = enable.IsChecked == true;
            q.StartTime = $"{hour.SelectedItem ?? "02"}:{minute.SelectedItem ?? "00"}";
            q.Daily = daily.IsChecked == true;
            q.WhenDone = actions[Math.Max(0, whenDone.SelectedIndex)].Key;
            if (q.ScheduleEnabled && TimeSpan.TryParse(q.StartTime, System.Globalization.CultureInfo.InvariantCulture, out var t) && t > DateTime.Now.TimeOfDay) q.LastScheduledRun = null;
            else if (q.ScheduleEnabled) q.LastScheduledRun = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            Settings.Current.Save();
            w.Close();
        });
        save.IsDefault = true;
        var cancel = Look.Button(L.T("إلغاء"), click: w.Close);
        cancel.IsCancel = true;
        row.Children.Add(save);
        row.Children.Add(cancel);
        root.Children.Add(row);
        w.Content = root;
        return w;
    }
}
