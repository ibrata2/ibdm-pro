using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace IbdmPro.Mac;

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
        public Geometry? Mark => R.Trusted ? Geometry.Parse(Look.Icons.Check) : Risky ? Geometry.Parse(Look.Icons.Warning) : null;
        public IBrush MarkBrush => R.Trusted ? Look.Green : Look.Red;
        public string? MarkTip => R.Trusted ? L.T("رافع موثوق") : Risky ? L.T("انتبه: برامج وألعاب من رافع غير موثوق — افحصها قبل التشغيل") : null;
        public IBrush SeedsBrush => R.Seeds > 20 ? Look.Green : R.Seeds > 0 ? Look.Ink : Look.Muted;
    }

    private const string Columns = "470,80,90,64,64,92,150";
    private static TorrentSearchWindow? _open;
    private readonly TextBox _query = Look.Input(ltr: true);
    private readonly ComboBox _kind = new() { Width = 140 };
    private readonly List<ResultRow> _all = [];
    private readonly ObservableCollection<ResultRow> _rows = [];
    private readonly Dictionary<string, ResultRow> _byHash = new(StringComparer.OrdinalIgnoreCase);
    private readonly ListBox _list = new();
    private readonly WrapPanel _sourceStatus = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _status = Look.Text("", 12.5, Look.Muted);
    private readonly Button _searchButton;
    private List<TorrentSource> _sources = TorrentSearch.LoadSources();
    private CancellationTokenSource? _cts;
    private bool _warned;
    private string _sortBy = "seeds";
    private bool _sortDesc = true;

    public static void Open(string? query = null)
    {
        if (_open is { IsVisible: true })
        {
            _open.Activate();
            if (!string.IsNullOrWhiteSpace(query)) { _open._query.Text = query; _open.Search(); }
            return;
        }
        var w = new TorrentSearchWindow();
        _open = w;
        w.Closed += (_, _) => { w._cts?.Cancel(); _open = null; };
        w.Show();
        w.Activate();
        if (!string.IsNullOrWhiteSpace(query)) { w._query.Text = query; w.Search(); }
        else w._query.Focus();
    }

    /// <summary>For snapshots: the window after a search, with these results and source answers.</summary>
    internal static TorrentSearchWindow Preview(string query, IEnumerable<TorrentResult> results, Dictionary<string, string> answers)
    {
        var w = new TorrentSearchWindow();
        w._query.Text = query;
        foreach (var r in results) w._all.Add(new ResultRow(r));
        w.Refresh();
        w.ShowSourceStatus(answers);
        w._status.Text = L.F("{0} نتيجة — أجاب {1} من {2} مصدر", w._all.Count, answers.Count, w._sources.Count(s => s.Enabled));
        return w;
    }

    private TorrentSearchWindow()
    {
        Look.Setup(this, L.T("بحث التورنت"), 1080, 680);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MinWidth = 720;
        MinHeight = 420;

        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };

        var top = new StackPanel();
        top.Children.Add(Look.Text(L.T("بحث التورنت"), 16, Look.Ink, bold: true));
        var hint = Look.Text(L.T("اكتب اسم لعبة أو فلم أو مسلسل أو برنامج أو أي شي — البرنامج يدور بكل مواقع التورنت بنفس الوقت."), 12, Look.Muted, wrap: true);
        hint.Margin = new Thickness(0, 3, 0, 10);
        top.Children.Add(hint);
        var bar = new DockPanel();
        _searchButton = Look.Button(L.T("بحث"), Look.Icons.Search, true, Search);
        _searchButton.IsDefault = true;
        _searchButton.Margin = new Thickness(8, 0, 0, 0);
        var sourcesButton = Look.Button(L.T("المصادر…"), Look.Icons.Cog, click: OpenSources);
        sourcesButton.Margin = new Thickness(8, 0, 0, 0);
        _kind.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(sourcesButton, Dock.Right);
        DockPanel.SetDock(_searchButton, Dock.Right);
        DockPanel.SetDock(_kind, Dock.Right);
        bar.Children.Add(sourcesButton);
        bar.Children.Add(_searchButton);
        bar.Children.Add(_kind);
        _query.Watermark = "ubuntu, big buck bunny…";
        bar.Children.Add(_query);
        top.Children.Add(bar);
        _kind.Items.Add(new ComboBoxItem { Content = L.T("كل الأنواع"), Tag = "" });
        foreach (var k in TorrentSearch.Kinds) _kind.Items.Add(new ComboBoxItem { Content = TorrentSearch.KindName(k), Tag = k });
        _kind.SelectedIndex = 0;
        _kind.SelectionChanged += (_, _) => Refresh();

        var warn = new DockPanel();
        var icon = Look.Icon(Look.Icons.Warning, 16, Look.Red);
        icon.Margin = new Thickness(0, 0, 10, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(icon, Dock.Left);
        warn.Children.Add(icon);
        warn.Children.Add(Look.Text(L.T("تنبيه أمان: البرامج والألعاب من التورنت (خصوصاً المكركة والمفعّلة) من أكثر الطرق اللي تنقل الفايروسات وسرقة الحسابات. نزّل من رافعين موثوقين (علامة ✔ الخضراء) والملفات الأكثر بذوراً، افحص الملف بمكافح الفايروسات قبل تشغيله، ولا تعطيه صلاحية المسؤول إذا ما تثق بيه."),
            12, Look.Ink, wrap: true));
        top.Children.Add(new Border { Background = Brush.Parse("#33F0B54A"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9), Margin = new Thickness(0, 10, 0, 0), Child = warn });
        top.Children.Add(_sourceStatus);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(Look.Button(L.T("تحميل"), Look.Icons.Download, true, DownloadSelected));
        buttons.Children.Add(Look.Button(L.T("صفحة التورنت"), Look.Icons.Link, click: () => { if (Selected() is { R.PageUrl: { } u }) Look.Open(u); }));
        buttons.Children.Add(Look.Button(L.T("نسخ الرابط"), Look.Icons.Magnet, click: async () =>
        {
            if (Selected() is { } r) try { await Look.SetClipboard(this, r.R.Link.Length > 0 ? r.R.Link : r.R.PageUrl ?? ""); } catch (Exception) { }
        }));
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        _status.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        root.Children.Add(new Border { BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 10, 0, 0), Child = BuildList(), ClipToBounds = true, Background = Look.Panel });
        Content = root;
        ShowSourceStatus(null);
    }

    private Control BuildList()
    {
        var header = new Grid { ColumnDefinitions = ColumnDefinitions.Parse(Columns), Height = 30 };
        void Head(int col, string text, string key)
        {
            var b = new Button { Content = Look.Text(text, 12, Look.Muted), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(8, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => { _sortDesc = _sortBy == key ? !_sortDesc : key is "seeds" or "peers" or "size" or "date"; _sortBy = key; Refresh(); };
            Grid.SetColumn(b, col);
            header.Children.Add(b);
        }
        Head(0, L.T("الاسم"), "name");
        Head(1, L.T("النوع"), "kind");
        Head(2, L.T("الحجم"), "size");
        Head(3, L.T("بذور"), "seeds");
        Head(4, L.T("نظراء"), "peers");
        Head(5, L.T("التاريخ"), "date");
        Head(6, L.T("المصدر"), "source");

        _list.ItemsSource = _rows;
        // rows line up with the header: no inner padding around each row
        _list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x)) { Setters = { new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(0)) } });
        _list.SelectionMode = SelectionMode.Single;
        _list.Background = Brushes.Transparent;
        _list.ItemTemplate = new FuncDataTemplate<ResultRow>((_, _) => RowView(), supportsRecycling: true);
        _list.DoubleTapped += (_, _) => DownloadSelected();

        var panel = new DockPanel { FlowDirection = FlowDirection.LeftToRight };
        var headBorder = new Border { Child = header, BorderBrush = Look.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(headBorder, Dock.Top);
        panel.Children.Add(headBorder);
        panel.Children.Add(_list);
        return new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    private static Control RowView()
    {
        var g = new Grid { ColumnDefinitions = ColumnDefinitions.Parse(Columns), Height = 32 };
        void Cell(int col, string path, IBrush? fg = null, double size = 12, string? brush = null)
        {
            var t = Look.Text("", size, fg);
            t.Margin = new Thickness(8, 0);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t[!TextBlock.TextProperty] = new Binding(path);
            t[!ToolTip.TipProperty] = new Binding(path);
            if (brush is not null) t[!TextBlock.ForegroundProperty] = new Binding(brush);
            Grid.SetColumn(t, col);
            g.Children.Add(t);
        }
        var name = new DockPanel { Margin = new Thickness(6, 0) };
        var mark = new PathIcon { Width = 13, Height = 13, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        mark[!PathIcon.DataProperty] = new Binding(nameof(ResultRow.Mark));
        mark[!PathIcon.ForegroundProperty] = new Binding(nameof(ResultRow.MarkBrush));
        mark[!ToolTip.TipProperty] = new Binding(nameof(ResultRow.MarkTip));
        mark[!IsVisibleProperty] = new Binding(nameof(ResultRow.Mark)) { Converter = Avalonia.Data.Converters.ObjectConverters.IsNotNull };
        var spacer = new Border { Width = 21 };
        spacer[!IsVisibleProperty] = new Binding(nameof(ResultRow.Mark)) { Converter = Avalonia.Data.Converters.ObjectConverters.IsNull };
        DockPanel.SetDock(mark, Dock.Left);
        DockPanel.SetDock(spacer, Dock.Left);
        name.Children.Add(mark);
        name.Children.Add(spacer);
        var text = Look.Text("", 13);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text[!TextBlock.TextProperty] = new Binding(nameof(ResultRow.Name));
        text[!ToolTip.TipProperty] = new Binding(nameof(ResultRow.Name));
        name.Children.Add(text);
        g.Children.Add(name);
        Cell(1, nameof(ResultRow.Kind), Look.Muted);
        Cell(2, nameof(ResultRow.SizeText), Look.Muted);
        Cell(3, nameof(ResultRow.SeedsText), null, 12.5, nameof(ResultRow.SeedsBrush));
        Cell(4, nameof(ResultRow.PeersText), Look.Muted);
        Cell(5, nameof(ResultRow.DateText), Look.Muted);
        Cell(6, nameof(ResultRow.Source), Look.Muted);
        return g;
    }

    /// <summary>Filters by kind and sorts, keeping the selection.</summary>
    private void Refresh()
    {
        var sel = Selected();
        var k = (_kind.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        IEnumerable<ResultRow> q = _all.Where(r => k.Length == 0 || r.R.Kind == k);
        Func<ResultRow, object> key = _sortBy switch
        {
            "name" => r => r.Name, "kind" => r => r.Kind, "size" => r => r.Size, "date" => r => r.Date,
            "source" => r => r.Source, "peers" => r => r.Peers, _ => r => r.Seeds,
        };
        q = _sortDesc ? q.OrderByDescending(key) : q.OrderBy(key);
        _rows.Clear();
        foreach (var r in q) _rows.Add(r);
        if (sel is not null && _rows.Contains(sel)) _list.SelectedItem = sel;
    }

    private ResultRow? Selected() => _list.SelectedItem as ResultRow;

    private static string Key(TorrentResult r)
    {
        var m = System.Text.RegularExpressions.Regex.Match(r.Link, "btih:([0-9a-zA-Z]{32,40})");
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : r.Link.Length > 0 ? r.Link : r.PageUrl ?? r.Name;
    }

    private async void Search()
    {
        var q = (_query.Text ?? "").Trim();
        if (q.Length < 2) { _query.Focus(); return; }
        if (Torrents.IsMagnet(q)) { TorrentWindow.Open(new CaptureRequest { Kind = "torrent", Url = q }); return; }
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _all.Clear();
        _byHash.Clear();
        Refresh();
        var enabled = _sources.Where(s => s.Enabled).ToList();
        if (enabled.Count == 0) { _status.Text = L.T("كل المصادر مطفية — فعّل مصدر من «المصادر…»"); return; }
        var answers = new Dictionary<string, string>();
        _status.Text = L.F("جاري البحث في {0} مصدر…", enabled.Count);
        ShowSourceStatus(answers);
        try
        {
            await TorrentSearch.SearchAsync(q, _sources, (source, results, error) => Dispatcher.UIThread.Post(() =>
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
                            _all.Remove(have);
                        }
                        var row = new ResultRow(r);
                        _byHash[key] = row;
                        _all.Add(row);
                    }
                    Refresh();
                }
                answers[source.Id] = error is null ? "ok:" + (results?.Count ?? 0) : "err:" + error;
                ShowSourceStatus(answers);
                _status.Text = L.F("{0} نتيجة — أجاب {1} من {2} مصدر", _all.Count, answers.Count, enabled.Count);
            }), cts.Token);
        }
        catch (OperationCanceledException) { return; }
        if (cts.IsCancellationRequested) return;
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        _status.Text = _all.Count == 0 ? L.T("لا توجد نتائج — جرّب اسماً آخر بالإنكليزي، أو حدّث المصادر") : L.F("{0} نتيجة", _all.Count);
        TorrentSearch.SaveSources(_sources);
    }

    private void ShowSourceStatus(Dictionary<string, string>? answers)
    {
        _sourceStatus.Children.Clear();
        foreach (var s in _sources.Where(s => s.Enabled))
        {
            string text;
            IBrush color;
            if (answers is null) { text = s.Name; color = Look.Muted; }
            else if (!answers.TryGetValue(s.Id, out var a)) { text = s.Name + " …"; color = Look.Muted; }
            else if (a.StartsWith("ok:")) { text = $"{s.Name} ✓ {a[3..]}"; color = Look.Green; }
            else { text = $"{s.Name} ✗"; color = Look.Red; }
            var route = s.ActiveUrl is { } u ? Unblock.RouteOf(u) : Unblock.Route.Direct;
            if (route == Unblock.Route.Proxy) text += "  " + L.T("(بروكسي)");
            else if (route == Unblock.Route.SecureDns) text += "  " + L.T("(DNS آمن)");
            var t = Look.Ltr(text, 11.5, color);
            var chip = new Border { Background = Look.Card, BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3), Margin = new Thickness(0, 0, 6, 4), Child = t };
            if (answers is not null && answers.TryGetValue(s.Id, out var e) && e.StartsWith("err:")) ToolTip.SetTip(chip, e[4..]);
            _sourceStatus.Children.Add(chip);
        }
    }

    private async void DownloadSelected()
    {
        if (Selected() is not { } row) return;
        if (row.Risky && !_warned)
        {
            var choice = await Look.Ask(this, L.T("تنبيه أمان"),
                L.T("هذا برنامج أو لعبة من رافع غير موثوق. ملفات مثل هذه ممكن تحتوي فايروسات أو برامج تسرق الحسابات.\n\nافحص الملف بمكافح الفايروسات قبل تشغيله، ولا تشغله كمسؤول إذا ما تثق بيه."),
                L.T("أفهم، كمّل التحميل"), L.T("إلغاء"));
            if (choice != 0) return;
            _warned = true;
        }
        var link = row.R.Link;
        if (link.Length == 0)
        {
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

    private async void OpenSources()
    {
        await new TorrentSourcesWindow(_sources).ShowDialog(this);
        _sources = TorrentSearch.LoadSources();
        ShowSourceStatus(null);
    }
}

/// <summary>"المصادر": the torrent sites the search asks — turn each on or off, add a site, and "تحديث المصادر".</summary>
public sealed class TorrentSourcesWindow : Window
{
    private readonly List<TorrentSource> _list;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _status = Look.Text("", 12.5, Look.Muted, wrap: true);
    private bool _busy;

    public TorrentSourcesWindow(List<TorrentSource> list)
    {
        _list = list.Select(Clone).ToList();
        Look.Setup(this, L.T("مصادر بحث التورنت"), 720, 560);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinHeight = 380;

        var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
        var head = new StackPanel();
        head.Children.Add(Look.Text(L.T("مصادر البحث"), 16, Look.Ink, bold: true));
        var hint = Look.Text(L.T("المواقع اللي يدور بيها البحث. «تحديث المصادر» يجيب المواقع الجديدة والعناوين الجديدة للمواقع اللي تغيّر عنوانها، ويفحص كل مصدر. المواقع المحظورة تنفتح تلقائياً عبر DNS آمن أو بروكسي."), 12, Look.Muted, wrap: true);
        hint.Margin = new Thickness(0, 3, 0, 10);
        head.Children.Add(hint);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        bottom.Children.Add(_status);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(Look.Button(L.T("إضافة مصدر…"), Look.Icons.Plus, click: AddSource));
        row.Children.Add(Look.Button(L.T("تحديث المصادر"), Look.Icons.Refresh, click: async () => await UpdateAsync()));
        row.Children.Add(Look.Button(L.T("حفظ"), Look.Icons.Check, true, () => { TorrentSearch.SaveSources(_list); Close(); }));
        var cancel = Look.Button(L.T("إلغاء"), click: Close);
        cancel.IsCancel = true;
        row.Children.Add(cancel);
        bottom.Children.Add(row);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        root.Children.Add(new Border
        {
            BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6), Background = Look.Panel,
            Child = new ScrollViewer { Content = _rows },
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
            var remove = new Button { Content = Look.Icon(Look.Icons.Delete, 14, Look.Red), Padding = new Thickness(7, 5), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            remove.Click += (_, _) => { _list.Remove(s); Fill(); };
            ToolTip.SetTip(remove, L.T("حذف المصدر"));
            DockPanel.SetDock(remove, Dock.Right);
            line.Children.Add(remove);
            var check = Look.Check(s.Name + (s.Note is { Length: > 0 } n ? $"  — {n}" : ""), s.Enabled);
            check.IsCheckedChanged += (_, _) => s.Enabled = check.IsChecked == true;
            var info = new StackPanel();
            info.Children.Add(check);
            var url = Look.Ltr(s.ActiveUrl ?? s.Urls.FirstOrDefault() ?? "", 11.5, Look.Muted);
            url.HorizontalAlignment = HorizontalAlignment.Left;
            url.Margin = new Thickness(28, 1, 0, 0);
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
        Look.Setup(w, L.T("إضافة مصدر"), 560, 360);
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        w.SizeToContent = SizeToContent.Height;
        w.CanResize = false;
        var types = new (string Key, string Text, string Example)[]
        {
            ("rss", L.T("RSS أو Torznab (من Jackett أو Prowlarr أو موقع فيه RSS)"), "http://127.0.0.1:9117/api/v2.0/indexers/all/results/torznab/api?apikey=KEY&t=search&q={q}"),
            ("apibay", L.T("موقع بنظام The Pirate Bay (apibay)"), "https://apibay.org"),
            ("yts", L.T("موقع بنظام YTS"), "https://yts.mx"),
            ("torrentscsv", L.T("موقع بنظام Torrents-CSV"), "https://torrents-csv.com"),
            ("knaben", L.T("Knaben"), "https://api.knaben.org/v1"),
            ("archive", L.T("Internet Archive"), "https://archive.org"),
        };
        var name = Look.Input();
        var url = Look.Input(ltr: true);
        var type = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var t in types) type.Items.Add(new ComboBoxItem { Content = t.Text, Tag = t.Key });
        var example = Look.Ltr("", 11.5, Look.Muted);
        example.TextWrapping = TextWrapping.Wrap;
        type.SelectionChanged += (_, _) => example.Text = L.T("مثال: ") + types[Math.Max(0, type.SelectedIndex)].Example;
        type.SelectedIndex = 0;
        var status = Look.Text("", 12, Look.Muted, wrap: true);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Look.Label(L.T("الاسم")));
        root.Children.Add(name);
        root.Children.Add(Look.Label(L.T("نوع الموقع")));
        root.Children.Add(type);
        root.Children.Add(Look.Label(L.T("العنوان ({q} مكان كلمة البحث)")));
        root.Children.Add(url);
        example.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(example);
        status.Margin = new Thickness(0, 10, 0, 0);
        root.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        Button ok = null!;
        ok = Look.Button(L.T("فحص وإضافة"), Look.Icons.Check, true, async () =>
        {
            var u = (url.Text ?? "").Trim();
            var key = (type.SelectedItem as ComboBoxItem)?.Tag as string ?? "rss";
            if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { status.Text = L.T("اكتب عنوان يبدي بـ http"); return; }
            if (key == "rss" && !u.Contains("{q}")) { status.Text = L.T("عنوان RSS/Torznab لازم بيه {q} مكان كلمة البحث"); return; }
            var s = new TorrentSource
            {
                Id = "user-" + Guid.NewGuid().ToString("N")[..8], Name = (name.Text ?? "").Trim() is { Length: > 0 } n ? n : new Uri(u).Host,
                Type = key, Urls = [u],
            };
            ok.IsEnabled = false;
            status.Text = L.T("جاري فحص المصدر…");
            var works = await TorrentSearch.ProbeAsync(s, CancellationToken.None);
            ok.IsEnabled = true;
            if (!works && await Look.Ask(w, L.T("المصدر ما جاوب"), L.T("ما وصلت نتائج من هذا المصدر. تضيفه على كل حال؟"), L.T("إضافة"), L.T("إلغاء")) != 0) return;
            _list.Add(s);
            Fill();
            w.Close();
        });
        buttons.Children.Add(ok);
        buttons.Children.Add(Look.Button(L.T("إلغاء"), click: w.Close));
        root.Children.Add(buttons);
        w.Content = root;
        _ = w.ShowDialog(this);
    }
}
