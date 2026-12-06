using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IbdmPro.Core;

namespace IbdmPro.App;

/// <summary>Renders every window to PNG files with sample data (IBDMPro.exe --snapshot &lt;folder&gt;).
/// The build uses it to check the windows really open and to see how they look; it never touches real settings.</summary>
public static class Snapshots
{
    public static void Run(IbdmApp app, string dir)
    {
        Directory.CreateDirectory(dir);
        var m = app.Manager;
        var s = Settings.Current;
        DownloadItem Item(string name, long total, double pct, DownloadStatus st, double speed = 0, string? error = null, int minutesAgo = 5)
        {
            var cat = s.CategoryFor(name);
            var i = new DownloadItem
            {
                FileName = name, TotalBytes = total, Category = cat.Name, Folder = s.FolderFor(cat), Url = "https://example.com/" + Uri.EscapeDataString(name),
                Resumable = true, Added = DateTime.Now.AddMinutes(-minutesAgo),
            };
            m.Add(i, start: false);
            i.Status = st;
            i.Downloaded = (long)(total * pct);
            i.Speed = speed;
            i.Error = error;
            if (st == DownloadStatus.Completed) i.Finished = DateTime.Now.AddMinutes(-minutesAgo + 1);
            return i;
        }
        Item("Windows 11 ISO.iso", 5_400_000_000, 0.42, DownloadStatus.Downloading, 9_800_000, minutesAgo: 1);
        Item("أغنية جديدة.mp3", 8_200_000, 1, DownloadStatus.Completed, minutesAgo: 30);
        Item("فيديو تجربة — Full HD.mp4", 245_000_000, 0.73, DownloadStatus.Downloading, 4_100_000, minutesAgo: 2);
        Item("برنامج التصميم.zip", 1_250_000_000, 0.18, DownloadStatus.Paused, minutesAgo: 60);
        Item("التقرير السنوي.pdf", 3_400_000, 1, DownloadStatus.Completed, minutesAgo: 90);
        Item("setup-x64.exe", 92_000_000, 0.05, DownloadStatus.Error, error: "الخادم رفض الطلب (403 Forbidden)", minutesAgo: 120);
        Item("صورة الغلاف.png", 2_100_000, 1, DownloadStatus.Completed, minutesAgo: 200);

        app.Main.ShowUpdateBadge("1.0.99");
        MessageCenter.SetForPreview(MessageFeed.Parse("""
            [{"id":"ad1","kind":"app","title":"IBRA LENS","text":"برنامج جديد للبحث عن الصور بالحاسبة بالوصف.","url":"https://ibraprogram.netlify.app/","date":"2026-11-10 09:00","image":"https://raw.githubusercontent.com/ibrata2/ibdm-pro/main/assets/ibdm-512.png"},
             {"id":"ad2","kind":"ad","title":"IBRA PLAYER","text":"مشغل ميديا بستايل زجاجي.","url":"https://ibraprogram.netlify.app/","date":"2026-11-09 09:00"}]
            """));
        StoreCenter.SetForPreview(StoreFeed.Parse("""
            [{"name":"IBRA LENS","slug":"ibra-lens","tagline":"ابحث عن صورك بالحاسبة بالوصف أو بصورة.","categories":["برامج"],"icon":"/icons/lens.png","screenshots":[],"createdAt":"2026-11-20T10:00:00Z"},
             {"name":"IBRA ZOMBIE","slug":"ibra-zombie","tagline":"لعبة نجاة من الزومبي بالعراق.","categories":["ألعاب"],"createdAt":"2026-11-22T10:00:00Z"}]
            """));
        app.Main.RefreshAd();
        app.Main.Sync();
        Save(app.Main, Path.Combine(dir, "1-main.png"));

        var probe = new ProbeResult { FinalUrl = "https://download.example.com/files/برنامج%20التصميم.zip", FileName = "برنامج التصميم.zip", Size = 1_250_000_000, Resumable = true, ContentType = "application/zip" };
        Save(InfoDialog.Preview(new CaptureRequest { Url = probe.FinalUrl }, probe, null), Path.Combine(dir, "2-file-info.png"));

        var media = YtDlp.Parse(SampleMedia, "https://www.youtube.com/watch?v=x");
        media.Thumbnail = null;
        Save(InfoDialog.Preview(new CaptureRequest { Kind = "media", Url = media.Url }, null, media), Path.Combine(dir, "3-video-qualities.png"));

        Save(new SettingsWindow(m), Path.Combine(dir, "4-settings.png"));

        // A download in progress over 8 connections, each at a different point.
        var running = m.Items.First(i => i.FileName.StartsWith("Windows"));
        running.Kind = DownloadKind.File;
        running.Url = "https://software.download.example.com/Windows11_24H2_Arabic_x64.iso";
        lock (running.Gate)
        {
            running.Segments.Clear();
            var part = running.TotalBytes / 8;
            double[] done = [1, 0.62, 0.48, 0.71, 0.35, 0.55, 0.2, 0.41];
            for (var k = 0; k < 8; k++)
            {
                var st = k * part;
                var en = k == 7 ? running.TotalBytes - 1 : st + part - 1;
                running.Segments.Add(new Segment { Start = st, End = en, Done = (long)((en - st + 1) * done[k]) });
            }
            running.Downloaded = running.Segments.Sum(x => Math.Min(x.Done, x.End - x.Start + 1));
        }
        Save(ProgressWindow.Preview(running, m), Path.Combine(dir, "6-progress.png"));
        Save(ExtensionGuide.Build(null), Path.Combine(dir, "7-extension-guide.png"));
        Save(new AboutWindow(), Path.Combine(dir, "5-about.png"));
        Save(new MessagesWindow(MessageFeed.Parse("""
            [{"id":"1","title":"عرض جديد على قناة البرامج","text":"نزل برنامج جديد على قناة التليكرام، ادخل وشوفه.","url":"https://t.me/ibraprogram","date":"2026-11-10 09:00"},
             {"id":"2","title":"تنبيه","text":"إذا ما يحمل فيديو من موقع معيّن، حدّث محرك الفيديو من الإعدادات.","date":"2026-11-01 12:00"}]
            """)), Path.Combine(dir, "8-messages.png"));
        var finished = m.Items.First(i => i.Status == DownloadStatus.Completed);
        finished.PageUrl = "https://www.example.com/music/page";
        Save(new PropertiesWindow(finished), Path.Combine(dir, "9-properties.png"));
        Save(CompleteWindow.Preview(finished), Path.Combine(dir, "18-complete.png"));
        var q = s.Queues[0];
        q.ScheduleEnabled = true; q.StartTime = "02:30"; q.Daily = true; q.WhenDone = "shutdown";
        Save(new ScheduleWindow(q), Path.Combine(dir, "10-schedule.png"));

        // Torrents: the add window with a torrent's files, the search, and the torrent section of the main window.
        var files = new List<TorrentFileEntry>
        {
            new("Big Buck Bunny 2008 1080p/Big.Buck.Bunny.2008.1080p.BluRay.x264.mkv", 1_850_000_000),
            new("Big Buck Bunny 2008 1080p/Subtitles/Arabic.srt", 48_000),
            new("Big Buck Bunny 2008 1080p/Subtitles/English.srt", 52_000),
            new("Big Buck Bunny 2008 1080p/Poster.jpg", 640_000),
            new("Big Buck Bunny 2008 1080p/Sample.mkv", 38_000_000),
        };
        var summary = new TorrentSummary("Big Buck Bunny 2008 1080p", files.Sum(f => f.Length), "dd8255ecdc7ca55fb0bbf81323d87062db1f6d1c", files);
        Save(TorrentWindow.Preview(m, TorrentSearch.Magnet(summary.InfoHash, summary.Name), summary, 1), Path.Combine(dir, "11-torrent-add.png"));

        TorrentResult R(string name, long size, int seeds, int peers, string date, string kind, string source, bool trusted = false) =>
            new(name, size, seeds, peers, DateTime.Parse(date), kind, "magnet:?xt=urn:btih:" + Guid.NewGuid().ToString("N") + "00000000", source, null, null, trusted);
        var results = new List<TorrentResult>
        {
            R("Big Buck Bunny (2008) [1080p] [BluRay] [YTS]", 1_420_000_000, 1284, 96, "2019-05-12", "movies", "YTS", true),
            R("Big.Buck.Bunny.2008.2160p.UHD.BluRay.x265-OpenFilm", 4_900_000_000, 642, 51, "2021-03-02", "movies", "1337x"),
            R("Big Buck Bunny 2008 720p WEB-DL", 416_000_000, 388, 17, "2017-08-24", "movies", "TorrentDownloads"),
            R("Big Buck Bunny — Blender Open Movie (Complete Production Files)", 9_700_000_000, 214, 22, "2015-01-10", "other", "Internet Archive", true),
            R("Big Buck Bunny Game Edition v1.2 x64 Portable", 1_100_000_000, 57, 9, "2024-06-30", "games", "Knaben · 1337x"),
            R("Big Buck Bunny Soundtrack (FLAC)", 320_000_000, 33, 2, "2018-02-14", "music", "LimeTorrents"),
            R("Big Buck Bunny Screensaver 3.0 Setup", 64_000_000, 12, 1, "2020-11-03", "software", "The Pirate Bay"),
        };
        var answers = new Dictionary<string, string>
        {
            ["knaben"] = "ok:21", ["tpb"] = "ok:21", ["1337x"] = "ok:6", ["bitsearch"] = "ok:20", ["limetorrents"] = "ok:40",
            ["torrentdownloads"] = "ok:50", ["bt4g"] = "ok:15", ["rutor"] = "ok:3", ["yts"] = "ok:4", ["torrentscsv"] = "ok:1", ["nyaa"] = "ok:0", ["archive"] = "ok:60",
        };
        Save(TorrentSearchWindow.Preview("big buck bunny", results, answers), Path.Combine(dir, "12-torrent-search.png"));

        DownloadItem T(string name, long total, double pct, DownloadStatus st, double speed, string info, bool seeding = false)
        {
            var i = Item(name, total, pct, st, speed, minutesAgo: 3);
            i.Kind = DownloadKind.Torrent;
            i.TorrentInfo = info;
            i.Seeding = seeding;
            return i;
        }
        T("Big Buck Bunny 2008 1080p", 1_888_740_000, 0.64, DownloadStatus.Downloading, 7_400_000, L.F("بذور {0} • نظراء {1} • رفع {2}/ث", 1284, 96, Fmt.Size(820_000)));
        T("ubuntu-26.04-desktop-amd64.iso", 6_517_612_871, 0.27, DownloadStatus.Downloading, 11_200_000, L.F("بذور {0} • نظراء {1} • رفع {2}/ث", 113, 40, Fmt.Size(1_300_000)));
        T("Sintel 2010 4K", 3_200_000_000, 1, DownloadStatus.Completed, 0, "", seeding: true);
        app.Main.SetFilter("torrent");
        app.Main.Sync();
        Save(app.Main, Path.Combine(dir, "13-main-torrent.png"));
        app.Main.SetFilter("all");
    }

    private static void Save(Window w, string file)
    {
        try
        {
            var content = (FrameworkElement)w.Content;
            w.Content = null;
            var size = new Size(w.Width, double.IsNaN(w.Height) ? 900 : w.Height);
            var frame = new Border { Background = w.Background, Child = content, FlowDirection = w.FlowDirection, Width = size.Width };
            TextElement.SetFontFamily(frame, w.FontFamily);
            TextElement.SetFontSize(frame, w.FontSize);
            TextElement.SetForeground(frame, w.Foreground);
            frame.Measure(new Size(size.Width, double.PositiveInfinity));
            var h = w.SizeToContent == SizeToContent.Height ? Math.Min(frame.DesiredSize.Height, 1400) : size.Height;
            frame.Height = h;
            frame.Measure(new Size(size.Width, h));
            frame.Arrange(new Rect(0, 0, size.Width, h));
            frame.UpdateLayout();
            const double scale = 1.25;
            var bmp = new RenderTargetBitmap((int)(size.Width * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(frame);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(file)) enc.Save(f);
            // the window gets its content back (the main window is pictured more than once)
            frame.Child = null;
            w.Content = content;
            Console.WriteLine($"snapshot {file}");
        }
        catch (Exception e)
        {
            File.WriteAllText(file + ".error.txt", e.ToString());
            Console.WriteLine($"snapshot failed {file}: {e}");
        }
    }

    private const string SampleMedia = """
    {"title":"فيديو تجربة | IBDM Pro","duration":212,"extractor_key":"Youtube","webpage_url":"https://www.youtube.com/watch?v=x","formats":[
     {"format_id":"140","ext":"m4a","vcodec":"none","acodec":"mp4a.40.2","abr":129,"filesize":3400000},
     {"format_id":"251","ext":"webm","vcodec":"none","acodec":"opus","abr":140,"filesize":3600000},
     {"format_id":"401","ext":"mp4","vcodec":"av01","acodec":"none","height":2160,"fps":30,"tbr":18000,"filesize":480000000},
     {"format_id":"137","ext":"mp4","vcodec":"avc1.640028","acodec":"none","height":1080,"fps":30,"tbr":4000,"filesize":96000000},
     {"format_id":"136","ext":"mp4","vcodec":"avc1.4d401f","acodec":"none","height":720,"fps":30,"tbr":2000,"filesize":48000000},
     {"format_id":"135","ext":"mp4","vcodec":"avc1.4d401e","acodec":"none","height":480,"fps":30,"tbr":1000,"filesize_approx":24000000},
     {"format_id":"18","ext":"mp4","vcodec":"avc1.42001E","acodec":"mp4a.40.2","height":360,"fps":30,"tbr":600,"filesize":15000000}]}
    """;
}
