using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IbdmPro.Core;

namespace IbdmPro.App;

/// <summary>"بحث التورنت": type a name (a game, a movie, a series, a program…) and every torrent site in the
/// sources list is searched at once; results arrive as each site answers, sorted by seeds. Blocked sites are
/// opened through a secure DNS or a proxy (only those sites).</summary>
public sealed class TorrentSearchWindow : Window
{
    public sealed class ResultRow(TorrentResult r)
    {
        public TorrentResult R { get; } = r;
        public string Name => R.Name;
        public string Kind => TorrentSearch.KindName(R.Kind);
        public long Size => R.Size;
        public string SizeText => R.Size > 0 ? Fmt.Size(R.Size) : "—";
        public int Seeds => R.Seeds;
        public string SeedsText => R.Seeds >= 0 ? R.Seeds.ToString() : "—";
        public int Peers => R.Peers;
        public string PeersText => R.Peers >= 0 ? R.Peers.ToString() : "—";
        public DateTime Date => R.Date ?? DateTime.MinValue;
        public string DateText => R.Date is { } d ? d.ToLocalTime().ToString("yyyy-MM-dd") : "";
        public string Source => R.Source;
        public bool Risky => R.Kind is "software" or "games" && !R.Trusted;
        public string Mark => R.Trusted ? "" : Risky ? "" : "";
        public Brush MarkBrush => R.Trusted ? Theme.Green : Theme.Red;
        public string MarkTip => R.Trusted ? L.T("رافع موثوق") : Risky ? L.T("انتبه: برامج وألعاب من رافع غير موثوق — افحصها قبل التشغيل") : "";
        public Brush SeedsBrush => R.Seeds > 20 ? Theme.Green : R.Seeds > 0 ? Theme.Ink : Theme.Muted;
    }

    private static TorrentSearchWindow? _open;
    private readonly TextBox _query = Ui.Input();
    private readonly ComboBox _kind = new() { Width = 130, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ObservableCollection<ResultRow> _rows = [];
    private readonly Dictionary<string, ResultRow> _byHash = new(StringComparer.OrdinalIgnoreCase);
    private readonly ListCollectionView _view;
    private readonly ListView _list = new();
    private readonly WrapPanel _sourceStatus = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _status = Ui.Text("", 12.5, Theme.Muted);
    private readonly Button _searchButton;
    private List<TorrentSource> _sources = TorrentSearch.LoadSources();
    private CancellationTokenSource? _cts;
    private bool _warned;
    private string _sortBy = "seeds";
    private bool _sortDesc = true;

    public static void Open(string? query = null)
    {
        if (_open is { IsLoaded: true })
        {
            Ui.ForceFront(_open);
            if (!string.IsNullOrWhiteSpace(query)) { _open._query.Text = query; _open.Search(); }
            return;
        }
        var w = new TorrentSearchWindow();
        var main = IbdmApp.Instance.Main;
        if (main is { IsVisible: true }) w.Owner = main;
        _open = w;
        w.Closed += (_, _) => { w._cts?.Cancel(); _open = null; };
        w.Show();
        Ui.ForceFront(w);
        if (!string.IsNullOrWhiteSpace(query)) { w._query.Text = query; w.Search(); }
        else w._query.Focus();
    }

    /// <summary>For --snapshot: the window after a search, with these results and source answers.</summary>
    internal static TorrentSearchWindow Preview(string query, IEnumerable<TorrentResult> results, Dictionary<string, string> answers)
    {
        var w = new TorrentSearchWindow();
        w._query.Text = query;
        foreach (var r in results) w._rows.Add(new ResultRow(r));
        w.ShowSourceStatus(answers);
        w._status.Text = L.F("{0} نتيجة — أجاب {1} من {2} مصدر", w._rows.Count, answers.Count, w._sources.Count(s => s.Enabled));
        return w;
    }

    private TorrentSearchWindow()
    {
        Ui.Setup(this, L.T("بحث التورنت"), 1080, 680);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MinWidth = 720;
        MinHeight = 420;
        _view = new ListCollectionView(_rows) { Filter = o => Matches((ResultRow)o) };
        ApplySort();

        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        // search bar
        var top = new StackPanel();
        top.Children.Add(Ui.Text(L.T("بحث التورنت"), 16, Theme.Ink, bold: true));
        var hint = Ui.Text(L.T("اكتب اسم لعبة أو فلم أو مسلسل أو برنامج أو أي شي — البرنامج يدور بكل مواقع التورنت بنفس الوقت."), 12, Theme.Muted, wrap: TextWrapping.Wrap);
        hint.Margin = new Thickness(0, 3, 0, 10);
        top.Children.Add(hint);
        var bar = new DockPanel();
        _searchButton = Ui.Button(L.T("بحث"), "", Theme.PrimaryButton, Search);
        _searchButton.IsDefault = true;
        _searchButton.Margin = new Thickness(8, 0, 0, 0);
        var sourcesButton = Ui.Button(L.T("المصادر…"), "", Theme.Button, OpenSources);
        sourcesButton.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(sourcesButton, Dock.Right);
        DockPanel.SetDock(_searchButton, Dock.Right);
        DockPanel.SetDock(_kind, Dock.Right);
        bar.Children.Add(sourcesButton);
        bar.Children.Add(_searchButton);
        bar.Children.Add(_kind);
        _query.FlowDirection = FlowDirection.LeftToRight;
        bar.Children.Add(_query);
        top.Children.Add(bar);
        _kind.Items.Add(new ComboBoxItem { Content = L.T("كل الأنواع"), Tag = "" });
        foreach (var k in TorrentSearch.Kinds) _kind.Items.Add(new ComboBoxItem { Content = TorrentSearch.KindName(k), Tag = k });
        _kind.SelectedIndex = 0;
        _kind.SelectionChanged += (_, _) => _view.Refresh();

        // safety warning
        var warn = new DockPanel();
        var icon = Ui.Glyph("", 16, Theme.Red);
        icon.Margin = new Thickness(0, 0, 10, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Left);
        warn.Children.Add(icon);
        warn.Children.Add(Ui.Text(L.T("تنبيه أمان: البرامج والألعاب من التورنت (خصوصاً المكركة والمفعّلة) من أكثر الطرق اللي تنقل الفايروسات وسرقة الحسابات. نزّل من رافعين موثوقين (علامة ✔ الخضراء) والملفات الأكثر بذوراً، افحص الملف بمكافح الفايروسات قبل تشغيله، ولا تعطيه صلاحية المسؤول إذا ما تثق بيه."),
            12, Theme.Ink, wrap: TextWrapping.Wrap));
        var warnBox = new Border { Background = Theme.GoldSoft, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 10, 0, 0), Child = warn };
        top.Children.Add(warnBox);
        top.Children.Add(_sourceStatus);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        // bottom: status + buttons
        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var download = Ui.Button(L.T("تحميل"), "", Theme.PrimaryButton, DownloadSelected);
        var page = Ui.Button(L.T("صفحة التورنت"), "", Theme.Button, () => { if (Selected() is { R.PageUrl: { } u }) Ui.Open(u); });
        var copy = Ui.Button(L.T("نسخ الرابط"), "", Theme.Button, () =>
        {
            if (Selected() is { } r) try { Clipboard.SetText(r.R.Link.Length > 0 ? r.R.Link : r.R.PageUrl ?? ""); } catch (Exception) { }
        });
        page.Margin = copy.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(download);
        buttons.Children.Add(page);
        buttons.Children.Add(copy);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        _status.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        BuildList();
        var listBox = new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 10, 0, 0), Child = _list, ClipToBounds = true };
        root.Children.Add(listBox);
        Content = root;
        ShowSourceStatus(null);
    }

    private void BuildList()
    {
        _list.Background = Theme.Bg;
        _list.Foreground = Theme.Ink;
        _list.BorderThickness = new Thickness(0);
        _list.ItemContainerStyle = Theme.Row;
        _list.ItemsSource = _view;
        _list.SelectionMode = SelectionMode.Single;
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
        var grid = new GridView { ColumnHeaderContainerStyle = Theme.Header, AllowsColumnReorder = false };

        var name = new FrameworkElementFactory(typeof(DockPanel));
        var mark = new FrameworkElementFactory(typeof(TextBlock));
        mark.SetValue(TextBlock.FontFamilyProperty, Theme.Icons);
        mark.SetValue(TextBlock.FontSizeProperty, 13.0);
        mark.SetValue(FrameworkElement.WidthProperty, 20.0);
        mark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        mark.SetValue(DockPanel.DockProperty, Dock.Left);
        mark.SetBinding(TextBlock.TextProperty, new Binding(nameof(ResultRow.Mark)));
        mark.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(ResultRow.MarkBrush)));
        mark.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(ResultRow.MarkTip)));
        name.AppendChild(mark);
        name.AppendChild(Cell(nameof(ResultRow.Name), null, 13));
        grid.Columns.Add(Column(L.T("الاسم"), 470, name, "name"));
        grid.Columns.Add(Column(L.T("النوع"), 80, Cell(nameof(ResultRow.Kind), Theme.Muted, 12), "kind"));
        grid.Columns.Add(Column(L.T("الحجم"), 90, Cell(nameof(ResultRow.SizeText), Theme.Muted, 12), "size"));
        grid.Columns.Add(Column(L.T("بذور"), 64, Cell(nameof(ResultRow.SeedsText), null, 12.5, nameof(ResultRow.SeedsBrush)), "seeds"));
        grid.Columns.Add(Column(L.T("نظراء"), 64, Cell(nameof(ResultRow.PeersText), Theme.Muted, 12), "peers"));
        grid.Columns.Add(Column(L.T("التاريخ"), 92, Cell(nameof(ResultRow.DateText), Theme.Muted, 12), "date"));
        grid.Columns.Add(Column(L.T("المصدر"), 150, Cell(nameof(ResultRow.Source), Theme.Muted, 12), "source"));
        _list.View = grid;
        _list.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(_list, d) is ListViewItem) DownloadSelected();
        };
    }

    private GridViewColumn Column(string header, double width, FrameworkElementFactory cell, string key)
    {
        var h = new GridViewColumnHeader { Content = header };
        h.Click += (_, _) =>
        {
            _sortDesc = _sortBy == key ? !_sortDesc : key is "seeds" or "peers" or "size" or "date";
            _sortBy = key;
            ApplySort();
        };
        return new GridViewColumn { Header = h, Width = width, CellTemplate = new DataTemplate { VisualTree = cell } };
    }

    private static FrameworkElementFactory Cell(string path, Brush? fg, double size, string? brushPath = null)
    {
        var t = new FrameworkElementFactory(typeof(TextBlock));
        t.SetBinding(TextBlock.TextProperty, new Binding(path) { Mode = BindingMode.OneWay });
        t.SetValue(TextBlock.FontSizeProperty, size);
        t.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        t.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        if (brushPath is not null) t.SetBinding(TextBlock.ForegroundProperty, new Binding(brushPath));
        else if (fg is not null) t.SetValue(TextBlock.ForegroundProperty, fg);
        t.SetBinding(FrameworkElement.ToolTipProperty, new Binding(path) { Mode = BindingMode.OneWay });
        return t;
    }

    private void ApplySort()
    {
        _view.SortDescriptions.Clear();
        var prop = _sortBy switch
        {
            "name" => nameof(ResultRow.Name), "kind" => nameof(ResultRow.Kind), "size" => nameof(ResultRow.Size),
            "date" => nameof(ResultRow.Date), "source" => nameof(ResultRow.Source), "peers" => nameof(ResultRow.Peers),
            _ => nameof(ResultRow.Seeds),
        };
        _view.SortDescriptions.Add(new SortDescription(prop, _sortDesc ? ListSortDirection.Descending : ListSortDirection.Ascending));
    }

    private bool Matches(ResultRow r) =>
        (_kind.SelectedItem as ComboBoxItem)?.Tag is not string k || k.Length == 0 || r.R.Kind == k;

    private ResultRow? Selected() => _list.SelectedItem as ResultRow;

    private static string Key(TorrentResult r)
    {
        var m = System.Text.RegularExpressions.Regex.Match(r.Link, "btih:([0-9a-zA-Z]{32,40})");
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : r.Link.Length > 0 ? r.Link : r.PageUrl ?? r.Name;
    }

    private async void Search()
    {
        var q = _query.Text.Trim();
        if (q.Length < 2) { _query.Focus(); return; }
        if (Torrents.IsMagnet(q)) { TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = q }); return; }
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _rows.Clear();
        _byHash.Clear();
        var enabled = _sources.Where(s => s.Enabled).ToList();
        if (enabled.Count == 0) { _status.Text = L.T("كل المصادر مطفية — فعّل مصدر من «المصادر…»"); return; }
        var answers = new Dictionary<string, string>();
        _status.Text = L.F("جاري البحث في {0} مصدر…", enabled.Count);
        ShowSourceStatus(answers);
        try
        {
            await TorrentSearch.SearchAsync(q, _sources, (source, results, error) => Dispatcher.BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested) return;
                if (results is not null)
                {
                    foreach (var r in results)
                    {
                        var key = Key(r);
                        if (_byHash.TryGetValue(key, out var have))
                        {
                            if (r.Seeds <= have.Seeds) continue;
                            _rows.Remove(have);
                        }
                        var row = new ResultRow(r);
                        _byHash[key] = row;
                        _rows.Add(row);
                    }
                }
                answers[source.Id] = error is null ? "ok:" + (results?.Count ?? 0) : "err:" + error;
                ShowSourceStatus(answers);
                _status.Text = L.F("{0} نتيجة — أجاب {1} من {2} مصدر", _rows.Count, answers.Count, enabled.Count);
            }), cts.Token);
        }
        catch (OperationCanceledException) { return; }
        if (cts.IsCancellationRequested) return;
        await Dispatcher.InvokeAsync(() => { }); // let the last answers land
        _status.Text = _rows.Count == 0 ? L.T("لا توجد نتائج — جرّب اسماً آخر بالإنكليزي، أو حدّث المصادر") : L.F("{0} نتيجة", _rows.Count);
        TorrentSearch.SaveSources(_sources); // the addresses that answered
    }

    /// <summary>One small label per source: still waiting, how many results, or why it failed (and whether it was
    /// opened through the secure DNS or a proxy).</summary>
    private void ShowSourceStatus(Dictionary<string, string>? answers)
    {
        _sourceStatus.Children.Clear();
        foreach (var s in _sources.Where(s => s.Enabled))
        {
            string text;
            Brush color;
            if (answers is null) { text = s.Name; color = Theme.Muted; }
            else if (!answers.TryGetValue(s.Id, out var a)) { text = s.Name + " …"; color = Theme.Muted; }
            else if (a.StartsWith("ok:")) { text = $"{s.Name} ✓ {a[3..]}"; color = Theme.Green; }
            else { text = $"{s.Name} ✗"; color = Theme.Red; }
            var route = s.ActiveUrl is { } u ? Unblock.RouteOf(u) : Unblock.Route.Direct;
            if (route == Unblock.Route.Proxy) text += "  " + L.T("(بروكسي)");
            else if (route == Unblock.Route.SecureDns) text += "  " + L.T("(DNS آمن)");
            var t = Ui.Text(text, 11.5, color);
            t.FlowDirection = FlowDirection.LeftToRight;
            var chip = new Border { Background = Theme.Card, BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 4), Child = t };
            if (answers is not null && answers.TryGetValue(s.Id, out var e) && e.StartsWith("err:")) chip.ToolTip = e[4..];
            _sourceStatus.Children.Add(chip);
        }
    }

    private async void DownloadSelected()
    {
        if (Selected() is not { } row) return;
        if (row.Risky && !_warned)
        {
            var choice = Ui.Ask(this, L.T("تنبيه أمان"),
                L.T("هذا برنامج أو لعبة من رافع غير موثوق. ملفات مثل هذه ممكن تحتوي فايروسات أو برامج تسرق الحسابات.\n\nافحص الملف بمكافح الفايروسات قبل تشغيله، ولا تشغله كمسؤول إذا ما تثق بيه."),
                L.T("أفهم، كمّل التحميل"), L.T("إلغاء"));
            if (choice != 0) return;
            _warned = true;
        }
        var link = row.R.Link;
        if (link.Length == 0)
        {
            // the site's list has no magnet (1337x…): it is on the torrent's own page
            _status.Text = L.T("جاري جلب رابط التورنت من صفحته…");
            try { link = await TorrentSearch.ResolveAsync(row.R, _sources) ?? ""; }
            catch (Exception e) { Log.Write($"resolve {row.R.PageUrl}: {e.Message}"); }
            if (link.Length == 0) { _status.Text = L.T("تعذّر جلب رابط التورنت — جرّب نتيجة ثانية"); return; }
            _status.Text = "";
        }
        TorrentWindow.Open(new CaptureRequest
        {
            Kind = "torrent", Url = link, PageUrl = row.R.PageUrl,
            FileName = link.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? FileNames.Clean(row.R.Name, "torrent") + ".torrent" : null,
        });
    }

    private void OpenSources()
    {
        var w = new TorrentSourcesWindow(_sources) { Owner = this };
        w.ShowDialog();
        _sources = TorrentSearch.LoadSources();
        ShowSourceStatus(null);
    }
}

/// <summary>"المصادر": the torrent sites the search asks — turn each on or off, add a site (RSS/Torznab from
/// Jackett or Prowlarr, or a site of a known kind), and "تحديث المصادر" to get new sites and new addresses.</summary>
public sealed class TorrentSourcesWindow : Window
{
    private readonly List<TorrentSource> _list;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _status = Ui.Text("", 12.5, Theme.Muted, wrap: TextWrapping.Wrap);
    private bool _busy;

    public TorrentSourcesWindow(List<TorrentSource> list)
    {
        _list = list.Select(Clone).ToList();
        Ui.Setup(this, L.T("مصادر بحث التورنت"), 720, 560);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinHeight = 380;

        var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        var head = new StackPanel();
        head.Children.Add(Ui.Text(L.T("مصادر البحث"), 16, Theme.Ink, bold: true));
        var hint = Ui.Text(L.T("المواقع اللي يدور بيها البحث. «تحديث المصادر» يجيب المواقع الجديدة والعناوين الجديدة للمواقع اللي تغيّر عنوانها، ويفحص كل مصدر. المواقع المحظورة تنفتح تلقائياً عبر DNS آمن أو بروكسي."), 12, Theme.Muted, wrap: TextWrapping.Wrap);
        hint.Margin = new Thickness(0, 3, 0, 10);
        head.Children.Add(hint);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        bottom.Children.Add(_status);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var add = Ui.Button(L.T("إضافة مصدر…"), "", Theme.Button, AddSource);
        var update = Ui.Button(L.T("تحديث المصادر"), "", Theme.Button, async () => await UpdateAsync());
        var save = Ui.Button(L.T("حفظ"), "", Theme.PrimaryButton, () => { TorrentSearch.SaveSources(_list); Close(); });
        var cancel = Ui.Button(L.T("إلغاء"), style: Theme.Button, click: Close);
        cancel.IsCancel = true;
        update.Margin = save.Margin = cancel.Margin = new Thickness(8, 0, 0, 0);
        row.Children.Add(add);
        row.Children.Add(update);
        row.Children.Add(save);
        row.Children.Add(cancel);
        bottom.Children.Add(row);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        root.Children.Add(new Border
        {
            BorderBrush = Theme.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6),
            Child = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        });
        Content = root;
        Fill();
    }

    private static TorrentSource Clone(TorrentSource s) => new()
    {
        Id = s.Id, Name = s.Name, Type = s.Type, Urls = [.. s.Urls], Enabled = s.Enabled, BuiltIn = s.BuiltIn, ActiveUrl = s.ActiveUrl, Note = s.Note,
        Pattern = s.Pattern, DetailPattern = s.DetailPattern, FilterWords = s.FilterWords,
    };

    private void Fill()
    {
        _rows.Children.Clear();
        foreach (var s in _list)
        {
            var line = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var remove = Ui.Button("", "", Theme.ToolButton, () => { _list.Remove(s); Fill(); });
            remove.ToolTip = L.T("حذف المصدر");
            DockPanel.SetDock(remove, Dock.Right);
            line.Children.Add(remove);
            var check = Ui.Check(s.Name + (s.Note is { Length: > 0 } n ? $"  — {n}" : ""), s.Enabled);
            check.Checked += (_, _) => s.Enabled = true;
            check.Unchecked += (_, _) => s.Enabled = false;
            var info = new StackPanel();
            info.Children.Add(check);
            var url = Ui.Text(s.ActiveUrl ?? s.Urls.FirstOrDefault() ?? "", 11.5, Theme.Muted);
            url.FlowDirection = FlowDirection.LeftToRight;
            url.HorizontalAlignment = HorizontalAlignment.Left;
            url.Margin = new Thickness(24, 1, 0, 0);
            url.TextTrimming = TextTrimming.CharacterEllipsis;
            info.Children.Add(url);
            line.Children.Add(info);
            _rows.Children.Add(line);
        }
    }

    private async Task UpdateAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var progress = new Progress<string>(t => _status.Text = t);
            var (added, working, total) = await TorrentSearch.UpdateSourcesAsync(_list, progress);
            _status.Text = L.F("تم: أضيف {0} مصدر جديد — {1} من {2} مصدر شغال", added, working, total);
            Fill();
        }
        catch (Exception e) { _status.Text = e.Message; }
        finally { _busy = false; }
    }

    private void AddSource()
    {
        var w = new Window();
        Ui.Setup(w, L.T("إضافة مصدر"), 560, 360);
        w.Owner = this;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        w.SizeToContent = SizeToContent.Height;
        w.ResizeMode = ResizeMode.NoResize;
        var types = new (string Key, string Text, string Example)[]
        {
            ("rss", L.T("RSS أو Torznab (من Jackett أو Prowlarr أو موقع فيه RSS)"), "http://127.0.0.1:9117/api/v2.0/indexers/all/results/torznab/api?apikey=KEY&t=search&q={q}"),
            ("apibay", L.T("موقع بنظام The Pirate Bay (apibay)"), "https://apibay.org"),
            ("yts", L.T("موقع بنظام YTS"), "https://yts.mx"),
            ("torrentscsv", L.T("موقع بنظام Torrents-CSV"), "https://torrents-csv.com"),
            ("knaben", L.T("Knaben"), "https://api.knaben.org/v1"),
            ("archive", L.T("Internet Archive"), "https://archive.org"),
        };
        var name = Ui.Input();
        var url = Ui.Input();
        url.FlowDirection = FlowDirection.LeftToRight;
        var type = new ComboBox();
        foreach (var t in types) type.Items.Add(new ComboBoxItem { Content = t.Text, Tag = t.Key });
        var example = Ui.Text("", 11.5, Theme.Muted, wrap: TextWrapping.Wrap);
        example.FlowDirection = FlowDirection.LeftToRight;
        type.SelectionChanged += (_, _) => example.Text = L.T("مثال: ") + types[Math.Max(0, type.SelectedIndex)].Example;
        type.SelectedIndex = 0;
        var status = Ui.Text("", 12, Theme.Muted, wrap: TextWrapping.Wrap);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Ui.Label(L.T("الاسم")));
        root.Children.Add(name);
        root.Children.Add(Ui.Label(L.T("نوع الموقع")));
        root.Children.Add(type);
        root.Children.Add(Ui.Label(L.T("العنوان ({q} مكان كلمة البحث)")));
        root.Children.Add(url);
        example.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(example);
        status.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        Button ok = null!;
        ok = Ui.Button(L.T("فحص وإضافة"), "", Theme.PrimaryButton, async () =>
        {
            var u = url.Text.Trim();
            var key = (type.SelectedItem as ComboBoxItem)?.Tag as string ?? "rss";
            if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { status.Text = L.T("اكتب عنوان يبدي بـ http"); return; }
            if (key == "rss" && !u.Contains("{q}")) { status.Text = L.T("عنوان RSS/Torznab لازم بيه {q} مكان كلمة البحث"); return; }
            var s = new TorrentSource
            {
                Id = "user-" + Guid.NewGuid().ToString("N")[..8], Name = name.Text.Trim() is { Length: > 0 } n ? n : new Uri(u).Host,
                Type = key, Urls = [u],
            };
            ok.IsEnabled = false;
            status.Text = L.T("جاري فحص المصدر…");
            var works = await TorrentSearch.ProbeAsync(s, CancellationToken.None);
            ok.IsEnabled = true;
            if (!works && Ui.Ask(w, L.T("المصدر ما جاوب"), L.T("ما وصلت نتائج من هذا المصدر. تضيفه على كل حال؟"), L.T("إضافة"), L.T("إلغاء")) != 0) return;
            _list.Add(s);
            Fill();
            w.Close();
        });
        var cancel = Ui.Button(L.T("إلغاء"), style: Theme.Button, click: w.Close);
        cancel.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        w.Content = root;
        w.ShowDialog();
    }
}
