using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IbdmPro.Core;

// Real end-to-end tests of the engine against tests/server.js.
var port = int.Parse(args[0]);
var data = args[1];
var baseUrl = $"http://127.0.0.1:{port}";
var work = Path.Combine(Path.GetTempPath(), "ibdm-test-" + Guid.NewGuid().ToString("N")[..6]);
Directory.CreateDirectory(work);
Paths.AppDataOverride = Path.Combine(work, "appdata");
var settings = new Settings { DownloadRoot = Path.Combine(work, "IBDM Pro"), Connections = 8, MaxParallel = 3 };
YtDlp.AutoUpdateOnFailure = false; // no updating the engine during the tests
Settings.Reset(settings);
var failures = 0;

void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}");
    if (!ok) failures++;
}

string Sha(string file) { using var s = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(s)); }

async Task<bool> WaitFor(Func<bool> cond, int seconds)
{
    var sw = Stopwatch.StartNew();
    while (sw.Elapsed.TotalSeconds < seconds) { if (cond()) return true; await Task.Delay(50); }
    return cond();
}

// ---------- names ----------
Check(FileNames.Clean("a|b:c?.mp4") == "a b c .mp4" || FileNames.Clean("a|b:c?.mp4") == "a b c.mp4", $"Clean strips illegal characters → '{FileNames.Clean("a|b:c?.mp4")}'");
Check(FileNames.Clean("CON.txt") == "_CON.txt", "Clean avoids reserved names");
var taken = new HashSet<string> { Path.Combine("d", "x.zip"), Path.Combine("d", "x (2).zip") };
Check(FileNames.Unique(Path.Combine("d", "x.zip"), taken.Contains) == Path.Combine("d", "x (3).zip"), "Unique numbers duplicates (2), (3)…");
Check(settings.CategoryFor("movie.MKV").Name == "فيديو" && settings.CategoryFor("a.rar").Name == "مضغوطات" && settings.CategoryFor("setup.exe").Name == "برامج"
      && settings.CategoryFor("song.mp3").Name == "صوتيات" && settings.CategoryFor("x.unknown").Name == Settings.OtherCategory, "files sorted into the right category");
Check(settings.ShouldCapture("a.zip", "https://site.com/a.zip", 5000) && !settings.ShouldCapture("a.html", "https://site.com/a.html", 5000)
      && !settings.ShouldCapture("a.zip", "https://mail.google.com/x", 5000), "capture rules: extensions and excluded sites");

Check(YtDlp.CleanUrl("https://www.youtube.com/watch?v=u8AjfvHBCSI&list=RDu8AjfvHBCSI&start_radio=1") == "https://www.youtube.com/watch?v=u8AjfvHBCSI"
      && YtDlp.CleanUrl("https://youtu.be/abc?si=x") == "https://youtu.be/abc" && YtDlp.CleanUrl("https://site.com/a?b=1") == "https://site.com/a?b=1",
      "YouTube mix/playlist links reduced to the single video");

// ---------- English ----------
L.Lang = "en";
Check(L.T("حفظ") == "Save" && L.F("{0} تحميلات", 3) == "3 downloads" && L.T("نص بدون ترجمة") == "نص بدون ترجمة" && L.T("فيديو") == "Video",
      $"English texts ({L.Count} translations)");
L.Lang = "ar";
Check(L.T("حفظ") == "حفظ" && L.F("{0} تحميلات", 3) == "3 تحميلات", "Arabic stays Arabic");

// ---------- probing ----------
var info = new RequestInfo();
var p1 = await Http.ProbeAsync($"{baseUrl}/file.bin", info);
Check(p1.Error is null && p1.Size == new FileInfo(Path.Combine(data, "file.bin")).Length && p1.Resumable && p1.FileName == "file.bin", $"probe: size {Fmt.Size(p1.Size)}, resumable={p1.Resumable}, name={p1.FileName}");
var p2 = await Http.ProbeAsync($"{baseUrl}/dl", info);
Check(p2.FileName == "ملف تجربة.zip", $"probe: Arabic name from Content-Disposition → '{p2.FileName}'");
var p3 = await Http.ProbeAsync($"{baseUrl}/redirect", info);
Check(p3.FinalUrl.EndsWith("/file.bin") && p3.FileName == "file.bin" && p3.Resumable, "probe follows redirects");
var p4 = await Http.ProbeAsync($"{baseUrl}/noranges.bin", info);
Check(!p4.Resumable && p4.Size > 0, "probe detects a server without ranges");
var p5 = await Http.ProbeAsync($"{baseUrl}/missing", info);
Check(p5.Error is not null, $"probe reports errors: {p5.Error}");
Check(Http.NameFrom(new ContentDispositionHeaderValue("attachment") { FileName = "\"" + Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("أغنية.mp3")) + "\"" }, "http://x/y", "http://x/y", null) == "أغنية.mp3",
      "UTF-8 name sent as Latin-1 is repaired");

// ---------- segmented download with pause / resume ----------
var manager = new DownloadManager(new Store(Path.Combine(work, "downloads.json")), () => settings);
DownloadItem MakeFile(ProbeResult p, string? cookies = null)
{
    var cat = settings.CategoryFor(p.FileName);
    return new DownloadItem
    {
        Kind = DownloadKind.File, Url = p.FinalUrl, FileName = p.FileName, TotalBytes = p.Size, Resumable = p.Resumable,
        Category = cat.Name, Folder = settings.FolderFor(cat), Request = new RequestInfo { Cookies = cookies },
    };
}

var big = MakeFile(p1);
var sw = Stopwatch.StartNew();
manager.Add(big, start: true);
await WaitFor(() => big.Percent > 30, 30);
var segsWhileRunning = big.Segments.Count;
manager.Pause(big);
await WaitFor(() => big.Status == DownloadStatus.Paused, 10);
var pausedAt = big.Downloaded;
Check(big.Status == DownloadStatus.Paused && pausedAt > 0 && pausedAt < big.TotalBytes && File.Exists(big.PartPath), $"paused at {big.Percent:0}% with {segsWhileRunning} connections, part file kept");
await Task.Delay(500);
Check(big.Downloaded == pausedAt, "nothing downloads while paused");

// resume with fewer connections than it started with
settings.Connections = 3;
manager.Resume(big);
await WaitFor(() => big.Status is DownloadStatus.Completed or DownloadStatus.Error, 120);
Check(big.Status == DownloadStatus.Completed, $"resumed and completed ({big.Error}) in {sw.Elapsed.TotalSeconds:0.0}s");
Check(File.Exists(big.FullPath) && !File.Exists(big.PartPath), $"saved to {big.FullPath}");
Check(File.Exists(big.FullPath) && Sha(big.FullPath) == Sha(Path.Combine(data, "file.bin")), "SHA-256 identical to the original");
Check(Path.GetDirectoryName(big.FullPath)!.EndsWith(Path.Combine("IBDM Pro", "Other")), "saved inside <downloads folder>\\Other (English folder names)");

// fast parallel download, check the connections split work
settings.Connections = 8;
var big2 = MakeFile(p1);
sw.Restart();
var maxSegs = 0;
manager.Add(big2, start: true);
while (big2.Status is not (DownloadStatus.Completed or DownloadStatus.Error) && sw.Elapsed.TotalSeconds < 60)
{
    lock (big2.Gate) maxSegs = Math.Max(maxSegs, big2.Segments.Count);
    await Task.Delay(20);
}
var oneConn = p1.Size / 3.0 / 1024 / 1024;
Check(big2.Status == DownloadStatus.Completed && Sha(big2.FullPath) == Sha(Path.Combine(data, "file.bin")),
      $"8 connections: {sw.Elapsed.TotalSeconds:0.0}s (one connection would take ~{oneConn:0}s), up to {maxSegs} ranges after splitting");
Check(Path.GetFileName(big2.FullPath) == "file (2).bin", $"second copy got a new name: {Path.GetFileName(big2.FullPath)}");

// server without ranges
var nr = MakeFile(p4);
manager.Add(nr, start: true);
await WaitFor(() => nr.Status is DownloadStatus.Completed or DownloadStatus.Error, 60);
Check(nr.Status == DownloadStatus.Completed && Sha(nr.FullPath) == Sha(Path.Combine(data, "small.bin")), "server without ranges: one connection, identical file");

// cookies from the browser
var withCookie = MakeFile(await Http.ProbeAsync($"{baseUrl}/needcookie.bin", new RequestInfo { Cookies = "session=abc" }), "session=abc");
manager.Add(withCookie, start: true);
await WaitFor(() => withCookie.Status is DownloadStatus.Completed or DownloadStatus.Error, 30);
Check(withCookie.Status == DownloadStatus.Completed, "browser cookies are sent with the download");
var noCookie = await Http.ProbeAsync($"{baseUrl}/needcookie.bin", new RequestInfo());
Check(noCookie.Error is not null, "without the cookie the server refuses (as expected)");

// cancelling a running download removes it from the list (and it does not come back)
var toCancel = MakeFile(p1);
manager.Add(toCancel, start: true);
await WaitFor(() => toCancel.Downloaded > 0, 20);
await manager.RemoveAsync(toCancel, deleteFile: false);
await Task.Delay(1500);
Check(!manager.Items.Contains(toCancel) && !File.Exists(toCancel.PartPath), "cancel: running download removed from the list, part file deleted");
Check(!new Store(Path.Combine(work, "downloads.json")).Items.Any(i => i.Id == toCancel.Id), "cancel: not in the saved list either");

// cancel is immediate: gone from the list at once, and "resume" can't bring it back
var quick = MakeFile(p1);
manager.Add(quick, start: true);
await WaitFor(() => quick.Downloaded > 0, 20);
var removing = manager.RemoveAsync(quick, deleteFile: false);
var goneAtOnce = !manager.Items.Contains(quick);
manager.Resume(quick);
await removing;
await Task.Delay(500);
Check(goneAtOnce && !manager.IsRunning(quick) && !manager.Items.Contains(quick) && !File.Exists(quick.PartPath), "cancel: removed at once, cannot be resumed");

// cookies go to yt-dlp as a cookies.txt file for the site
using (var cf = YtDlp.CookieFile.For(new RequestInfo { Cookies = "sessionid=abc; csrftoken=x=y" }, "https://www.instagram.com/reel/1/"))
{
    var text = File.ReadAllText(cf!.Path);
    Check(text.StartsWith("# Netscape HTTP Cookie File") && text.Contains(".instagram.com\tTRUE\t/\tTRUE\t") && text.Contains("\tsessionid\tabc\n") && text.Contains("\tcsrftoken\tx=y\n"), "cookies.txt for yt-dlp");
}

// list survives a restart, with progress
manager.Save();
var reloaded = new Store(Path.Combine(work, "downloads.json"));
Check(reloaded.Items.Count == manager.Items.Count && reloaded.Items.Any(i => i.FileName == "file.bin" && i.Status == DownloadStatus.Completed), "download list saved and reloaded");

// ---------- media through yt-dlp ----------
try
{
    var media = await YtDlp.GetInfoAsync($"{baseUrl}/page.html", new RequestInfo());
    Console.WriteLine($"      media: '{media.Title}' {Fmt.Duration(media.Duration)} options: " + string.Join(" | ", media.Options.Select(o => $"{o.Label} {o.SizeText}")));
    Check(media.Options.Any(o => !o.AudioOnly) && media.Options.Any(o => o.AudioOnly), "yt-dlp lists video qualities and audio-only");
    Check(media.Title.Contains("تجربة") || media.Title.Length > 0, $"title read: {media.Title}");

    var v = media.Options.First(o => !o.AudioOnly);
    var cat = settings.CategoryNamed("فيديو")!;
    var vid = new DownloadItem { Kind = DownloadKind.Media, Url = media.Url, FileName = FileNames.Clean(media.Title) + "." + v.Ext, FormatSpec = v.FormatSpec, TotalBytes = v.Size, Folder = settings.FolderFor(cat), Category = cat.Name };
    manager.Add(vid, start: true);
    await WaitFor(() => vid.Status is DownloadStatus.Completed or DownloadStatus.Error, 60);
    Check(vid.Status == DownloadStatus.Completed && File.Exists(vid.FullPath), $"video downloaded: {vid.FullPath} ({vid.Error})");

    var a = media.Options.First(o => o.AudioOnly && o.AudioFormat == "mp3");
    var acat = settings.CategoryNamed("صوتيات")!;
    var aud = new DownloadItem { Kind = DownloadKind.Media, Url = media.Url, FileName = FileNames.Clean(media.Title) + ".mp3", FormatSpec = a.FormatSpec, AudioOnly = true, AudioFormat = "mp3", Folder = settings.FolderFor(acat), Category = acat.Name };
    manager.Add(aud, start: true);
    await WaitFor(() => aud.Status is DownloadStatus.Completed or DownloadStatus.Error, 60);
    Check(aud.Status == DownloadStatus.Completed && aud.FullPath.EndsWith(".mp3") && File.Exists(aud.FullPath), $"audio only (mp3): {aud.FullPath} ({aud.Error})");
}
catch (Exception e) { Check(false, "yt-dlp: " + e.Message); }

// cancelling a running video download (yt-dlp) removes it too
{
    var vcat = settings.CategoryNamed("فيديو")!;
    var slow = new DownloadItem { Kind = DownloadKind.Media, Url = $"{baseUrl}/big.mp4", FileName = "big.mp4", FormatSpec = "best", Folder = settings.FolderFor(vcat), Category = vcat.Name };
    manager.Add(slow, start: true);
    await WaitFor(() => slow.Downloaded > 0, 30);
    var gotData = slow.Downloaded > 0;
    await manager.RemoveAsync(slow, deleteFile: false);
    await Task.Delay(2000);
    var leftovers = Directory.GetFiles(slow.Folder, "big.*");
    Check(gotData && !manager.Items.Contains(slow) && leftovers.Length == 0, $"cancel video: removed from the list, leftovers: {string.Join(",", leftovers.Select(Path.GetFileName))}");
}

// parse a real-looking YouTube answer
var yt = YtDlp.Parse(File.ReadAllText(Path.Combine(data, "yt.json")), "https://youtube.com/watch?v=x");
Console.WriteLine("      youtube-like: " + string.Join(" | ", yt.Options.Select(o => $"{o.Label} {o.SizeText} [{o.FormatSpec}]")));
var o1080 = yt.Options.FirstOrDefault(o => o.Height == 1080);
Check(o1080 is not null && o1080.FormatSpec.StartsWith("137+140") && o1080.Size == 100_000_000 + 5_000_000 && o1080.Ext == "mp4", "1080p picks H.264/MP4 + M4A audio, exact size = video + audio");
Check(yt.Options.First().Height == 2160 && yt.Options.Count(o => o.AudioOnly) == 2, "highest quality first, audio-only choices included");

var dm = YtDlp.Parse("""
{"title":"dm","duration":100,"extractor_key":"Dailymotion","formats":[
 {"format_id":"hls-audio-aac-64000","ext":"mp4","vcodec":"none","protocol":"m3u8_native","tbr":64},
 {"format_id":"hls-380","ext":"mp4","vcodec":"avc1.4d401e","height":380,"protocol":"m3u8_native","tbr":800},
 {"format_id":"hls-720","ext":"mp4","vcodec":"avc1.64001f","height":720,"protocol":"m3u8_native","tbr":2200}]}
""", "https://www.dailymotion.com/video/x");
var dm720 = dm.Options.FirstOrDefault(o => o.Height == 720);
Check(dm720 is not null && dm720.FormatSpec.StartsWith("hls-720+hls-audio-aac-64000"), "Dailymotion-style (picture and sound listed apart, sound codec not named): the sound is added");

// ---------- the local server the extension talks to ----------
using var server = new LocalServer(port + 1) { Version = "9.9.9" };
CaptureRequest? got = null;
server.Captured += r => got = r;
server.Start();
using var hc = new HttpClient();
var ping = await hc.GetStringAsync($"http://127.0.0.1:{port + 1}/ping");
Check(ping.Contains("\"app\":\"IBDM Pro\"") && ping.Contains("9.9.9") && ping.Contains("\"zip\""), "extension ping returns version and capture list");
async Task<int> Post(string path, string? origin, bool marked)
{
    var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port + 1}{path}")
    { Content = new StringContent("{\"kind\":\"file\",\"url\":\"https://x.com/a.zip\",\"fileName\":\"a.zip\",\"size\":123}", Encoding.UTF8, "application/json") };
    if (origin is not null) req.Headers.Add("Origin", origin);
    if (marked) req.Headers.Add("X-IBDM-Pro", "1");
    return (int)(await hc.SendAsync(req)).StatusCode;
}
Check(await Post("/add", "https://evil.example", true) == 403 && got is null, "a normal website is refused");
Check(await Post("/add", "chrome-extension://abc", false) == 404 && got is null, "a request without the extension header is refused");
Check(await Post("/add", "chrome-extension://abc", true) == 200 && await WaitFor(() => got?.FileName == "a.zip" && got.Size == 123, 3), "the extension's download reaches the app");

// ---------- renamed folders (Arabic type folders → English, list repointed) ----------
{
    var root = Path.Combine(work, "rename-test");
    Directory.CreateDirectory(Path.Combine(root, "فيديو"));
    File.WriteAllText(Path.Combine(root, "فيديو", "clip.mp4"), "x");
    File.WriteAllText(Path.Combine(root, "فيديو", "half.mkv.ibdmpart"), "x");
    var listFile = Path.Combine(Paths.AppData, "downloads.json");
    var before = File.Exists(listFile) ? File.ReadAllText(listFile) : null;
    File.WriteAllText(listFile, JsonSerializer.Serialize(new[]
    {
        new { FileName = "clip.mp4", Folder = Path.Combine(root, "فيديو") },
        new { FileName = "half.mkv", Folder = Path.Combine(root, "فيديو") },
        new { FileName = "elsewhere.zip", Folder = Path.Combine(work, "custom") },
    }));
    var old = new Settings { DownloadRoot = root, FoldersRenamed = false };
    old.Categories.First(c => c.Name == "فيديو").Folder = "فيديو";
    old.RenameFolders();
    var after = File.ReadAllText(listFile);
    Check(File.Exists(Path.Combine(root, "Video", "clip.mp4")) && File.Exists(Path.Combine(root, "Video", "half.mkv.ibdmpart")) && !Directory.Exists(Path.Combine(root, "فيديو")),
        "rename: the Arabic type folder becomes English with its files (finished and unfinished)");
    Check(old.Categories.First(c => c.Name == "فيديو").Folder == "Video" && old.FoldersRenamed, "rename: settings point at the new folder");
    Check(after.Contains(JsonSerializer.Serialize(Path.Combine(root, "Video")).Trim('"')) && after.Contains("custom"), "rename: the download list follows the files, other folders untouched");
    if (before is null) File.Delete(listFile); else File.WriteAllText(listFile, before);
}

// ---------- playlists ----------
Check(YtDlp.IsPlaylistUrl("https://www.youtube.com/playlist?list=PLabc") && YtDlp.IsPlaylistUrl("https://www.youtube.com/watch?v=x&list=PLabc")
      && !YtDlp.IsPlaylistUrl("https://www.youtube.com/watch?v=x&list=RDx") && !YtDlp.IsPlaylistUrl("https://www.youtube.com/watch?v=x"),
      "playlist links recognised (radio mixes left out)");
Check(YtDlp.PlaylistUrl("https://www.youtube.com/watch?v=x&list=PLabc&index=3") == "https://www.youtube.com/playlist?list=PLabc", "playlist address from a video inside it");
var pl = YtDlp.ParsePlaylist("""{"title":"My list","entries":[{"id":"a1","title":"One","duration":61},{"id":"a2","title":"[Private video]"},{"url":"https://www.youtube.com/watch?v=a3","title":"Three"}]}""");
Check(pl.Title == "My list" && pl.Entries.Count == 2 && pl.Entries[0].Url == "https://www.youtube.com/watch?v=a1" && pl.Entries[1].Title == "Three", "playlist entries read, private ones skipped");
Check(YtDlp.SpecFor("720").Contains("height<=720") && YtDlp.SpecFor("audio") == "ba/b", "quality for many videos at once");

// ---------- MEGA (fixture encrypted independently, the way MEGA does) ----------
{
    using var fx = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, "mega.json")));
    var key = fx.RootElement.GetProperty("key").GetString()!;
    var link = $"https://mega.nz/file/AbCdEfGh#{key}";
    Check(Mega.IsFileLink(link) && Mega.IsFileLink($"https://mega.nz/#!AbCdEfGh!{key}") && !Mega.IsFileLink("https://mega.nz/folder/AbCdEfGh#x") && Mega.IsFolderLink("https://mega.nz/folder/AbCdEfGh#x"),
        "MEGA: file links recognised (new and old form), folder links told apart");
    Check(Mega.DecryptName(fx.RootElement.GetProperty("at").GetString()!, key) == "فيديو test.mp4", "MEGA: the file name is decrypted from the attributes");
    var plain = Convert.FromBase64String(fx.RootElement.GetProperty("plain").GetString()!);
    var encFile = Path.Combine(work, "mega.bin");
    File.WriteAllBytes(encFile, Convert.FromBase64String(fx.RootElement.GetProperty("cipher").GetString()!));
    await Mega.DecryptFileAsync(encFile, key);
    Check(File.ReadAllBytes(encFile).AsSpan().SequenceEqual(plain), "MEGA: the downloaded file decrypts to the original (AES-CTR)");
    var (k, n) = Mega.Keys(key);
    var piece = Convert.FromBase64String(fx.RootElement.GetProperty("cipher").GetString()!).AsSpan(1000, 777).ToArray();
    Mega.Ctr(k, n, 1000, piece);
    Check(piece.AsSpan().SequenceEqual(plain.AsSpan(1000, 777)), "MEGA: decrypting from the middle of the file works (for resumed parts)");
}

// ---------- download scheduler ----------
{
    var q = new Settings.DownloadQueue { Name = "night", ScheduleEnabled = true, StartTime = "02:00", Daily = false };
    var d = new DateTime(2026, 11, 10, 1, 59, 0);
    Check(!q.IsDue(d) && q.IsDue(d.AddMinutes(1)) && q.IsDue(d.AddHours(3)) && !q.IsDue(d.AddHours(9)), "schedule: due from the start time (up to 6 hours late), not before");
    q.MarkScheduledRun(d.AddMinutes(1));
    Check(!q.ScheduleEnabled && !q.IsDue(d.AddMinutes(2)), "schedule: a one-time schedule switches off after it ran");
    var daily = new Settings.DownloadQueue { ScheduleEnabled = true, StartTime = "23:30", Daily = true };
    daily.MarkScheduledRun(new DateTime(2026, 11, 10, 23, 30, 0));
    Check(daily.ScheduleEnabled && !daily.IsDue(new DateTime(2026, 11, 10, 23, 45, 0)) && daily.IsDue(new DateTime(2026, 11, 11, 23, 31, 0)), "schedule: a daily schedule runs once a day");
}

// ---------- messages from the developer ----------
var feed = MessageFeed.Parse("""
[{"id":"a","title":"Old","text":"old news","date":"2026-01-01 10:00","lang":"all"},
 {"id":"b","title":"جديد","text":"خبر","url":"https://t.me/ibraprogram","date":"2026-11-10 09:00","lang":"ar"},
 {"id":"c","title":"English only","text":"x","date":"2026-11-09 09:00","lang":"en"},
 {"id":"d","title":"Expired","text":"x","date":"2026-02-01 09:00","expires":"2026-03-01"},
 {"id":"e","title":"","text":"written by the send action","url":null,"date":"2026-11-08 09:00","expires":null,"lang":"all"},
 {"id":"","title":"no id","text":"x"}]
""");
Check(feed.Count == 5 && feed[0].Id == "b" && feed[0].HasLink, "messages: parsed newest first, empty ids skipped, link read");
var mine = MessageFeed.Current(feed, "ar", new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc));
Check(mine.Select(m => m.Id).OrderBy(x => x).SequenceEqual(["a", "b", "e"]), "messages: other language and expired ones are left out");
Check(MessageFeed.FirstRun && MessageFeed.Unseen(mine).Count == 3, "messages: all new before anything was shown");
MessageFeed.MarkSeen(["a", "e"]);
Check(!MessageFeed.FirstRun && MessageFeed.Unseen(mine).Select(m => m.Id).SequenceEqual(["b"]), "messages: a shown message is not shown again");
var ads = MessageFeed.Parse("""[{"id":"x1","kind":"ad","title":"old ad","date":"2026-11-01 10:00"},{"id":"x2","kind":"app","title":"IBRA LENS","date":"2026-11-09 10:00"},{"id":"x3","title":"plain","date":"2026-11-10 10:00"}]""");
Check(MessageFeed.CurrentAd(ads)?.Id == "x2", "ads: the side bar shows the newest ad / new program, not plain messages");
MessageFeed.CloseAd("x2");
Check(MessageFeed.CurrentAd(ads)?.Id == "x1", "ads: a closed ad gives way to the next one");

// A file from a short link with no type in its name is named after its content.
var noType = Path.Combine(Path.GetTempPath(), "RAtGm6Zj");
File.WriteAllBytes(noType, [0x4D, 0x5A, 0x90, 0, 3, 0, 0, 0]);
var named = DownloadManager.NameByContent(noType);
Check(named.EndsWith("RAtGm6Zj.exe") && File.Exists(named), "a file with no type is named by its content (exe)");
File.Delete(named);
var withType = Path.Combine(Path.GetTempPath(), "setup-v2.zip");
File.WriteAllBytes(withType, [0x4D, 0x5A, 0, 0]);
Check(DownloadManager.NameByContent(withType) == withType, "a file that has a type keeps its name");
File.Delete(withType);

// IBRA STORE slide show: newest first, the first 10, site paths made into links, other shapes of the list read too.
var store = StoreFeed.Parse("""
[{"name":"Old","slug":"old","tagline":"x","categories":["برامج"],"icon":"/i/old.png","screenshots":[],"createdAt":"2026-01-01T00:00:00Z"},
 {"name":"New","slug":"new app","tagline":"y","categories":["ألعاب","x"],"icon":"https://cdn.example.com/i.png","screenshots":["/s/1.jpg","/s/2.jpg"],"createdAt":"2026-11-20T10:00:00Z"},
 {"name":"","slug":"no-name"},
 {"name":"Mid","slug":"mid","createdAt":1767500000}]
""");
Check(store.Select(a => a.Slug).SequenceEqual(["new app", "mid", "old"]), "store: newest first, nameless left out");
Check(store[0].Background == "https://ibraprogram.netlify.app/s/1.jpg" && store[0].Category == "ألعاب" && store[2].Background == "https://ibraprogram.netlify.app/i/old.png"
    && store[0].PageUrl == "https://ibraprogram.netlify.app/app/new%20app" && store[1].Background is null, "store: picture, section and page link");
var many = "[" + string.Join(",", Enumerable.Range(1, 14).Select(i => $"{{\"name\":\"A{i}\",\"slug\":\"a{i}\",\"createdAt\":\"2026-11-{i:00}\"}}")) + "]";
Check(StoreFeed.Parse(many).Count == 10 && StoreFeed.Parse(many)[0].Slug == "a14" && StoreFeed.Parse("{\"apps\":" + many + "}").Count == 10, "store: only the newest 10");

manager.Dispose();

// Torrents: one engine on this computer shares a file; the app's torrent engine downloads it from that engine.
{
    var tdir = Path.Combine(work, "torrent");
    var seedDir = Path.Combine(tdir, "seed");
    Directory.CreateDirectory(seedDir);
    var bytes = new byte[3_000_000];
    new Random(7).NextBytes(bytes);
    File.WriteAllBytes(Path.Combine(seedDir, "sample.bin"), bytes);
    var dict = await new MonoTorrent.TorrentCreator().CreateAsync(new MonoTorrent.TorrentFileSource(Path.Combine(seedDir, "sample.bin")));
    var torrentPath = Path.Combine(tdir, "sample.torrent");
    File.WriteAllBytes(torrentPath, dict.Encode().ToArray());
    var summary = Torrents.Read(torrentPath);
    Check(summary is { Name: "sample.bin", Size: 3_000_000, Files.Count: 1 }, "torrent: name, size and files read from a .torrent file");
    Check(Torrents.IsMagnet("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=Some+Name")
          && Torrents.MagnetName("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=Some+Name") == "Some Name", "torrent: magnet link name");
    Check(Torrents.MagnetSelectOnly("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=X&so=5,18") is { Count: 2 } so1 && so1.Contains(5) && so1.Contains(18)
          && Torrents.MagnetSelectOnly("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&so=0-2,7") is { Count: 4 }
          && Torrents.MagnetSelectOnly("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=X") is null, "torrent: a magnet link's chosen files (so=)");
    Check(Torrents.FilesOf(new DownloadItem { Kind = DownloadKind.Torrent, Url = torrentPath }) is { Files.Count: 1 } fo && fo.Files[0].Index == 0,
          "torrent: the files of a torrent in the list can be read again to choose them");

    var seedPort = 47000 + Random.Shared.Next(1000);
    MonoTorrent.Client.EngineSettings Local(string cache, int p) => new MonoTorrent.Client.EngineSettingsBuilder
    {
        CacheDirectory = Path.Combine(tdir, cache), AllowPortForwarding = false, AllowLocalPeerDiscovery = false, DhtEndPoint = null,
        ListenEndPoints = new Dictionary<string, System.Net.IPEndPoint> { ["ipv4"] = new(System.Net.IPAddress.Loopback, p) },
    }.ToSettings();
    var seeder = new MonoTorrent.Client.ClientEngine(Local("c1", seedPort));
    var seed = await seeder.AddAsync(torrentPath, seedDir);
    await seed.StartAsync();
    Torrents.SettingsOverride = Local("c2", seedPort + 1);
    var titem = new DownloadItem { Kind = DownloadKind.Torrent, Url = Torrents.Keep(torrentPath), Folder = Path.Combine(tdir, "down"), FileName = "sample.bin" };
    using var tcts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
    var run = Torrents.DownloadAsync(titem, tcts.Token);
    var engine = await Torrents.EngineAsync();
    // no tracker or DHT here: tell it where the sharing engine is, until it has the file
    while (!run.IsCompleted)
    {
        foreach (var t in engine.Torrents) await t.AddPeerAsync(new MonoTorrent.PeerInfo(new Uri($"ipv4://127.0.0.1:{seedPort}")));
        await Task.WhenAny(run, Task.Delay(1500));
    }
    try { await run; } catch (Exception e) { Console.WriteLine("torrent: " + e.Message); }
    var tfile = Path.Combine(titem.Folder, "sample.bin");
    Check(File.Exists(tfile) && File.ReadAllBytes(tfile).AsSpan().SequenceEqual(bytes) && titem.Downloaded == bytes.Length,
        "torrent: the whole file downloaded from another computer (peer) and checked");
    await Torrents.ShutdownAsync();
    await seeder.StopAllAsync();
}

// Torrent search: each site's answer is read into the same results; names say what they are.
{
    var bay = TorrentSearch.ParseApiBay("""
[{"id":"77","name":"Some.Game-FitGirl Repack","info_hash":"0123456789ABCDEF0123456789ABCDEF01234567","leechers":"5","seeders":"120","num_files":"3","size":"1048576","username":"someone","added":"1700000000","status":"trusted","category":"401","imdb":""},
 {"id":"78","name":"adult","info_hash":"1123456789ABCDEF0123456789ABCDEF01234567","leechers":"1","seeders":"9","size":"1","username":"x","added":"1","status":"member","category":"501"}]
""", "TPB");
    Check(bay.Count == 1 && bay[0].Kind == "games" && bay[0].Seeds == 120 && bay[0].Trusted && bay[0].Link.StartsWith("magnet:?xt=urn:btih:0123456789ABCDEF")
          && bay[0].Date?.Year == 2023, "torrent search: Pirate Bay answer (adult left out)");
    Check(TorrentSearch.ParseApiBay("""[{"id":"0","name":"No results returned","info_hash":"0000000000000000000000000000000000000000","leechers":"0","seeders":"0","size":"0","category":"0"}]""", "TPB").Count == 0,
        "torrent search: Pirate Bay 'no results'");
    var yts = TorrentSearch.ParseYts("""
{"status":"ok","data":{"movie_count":1,"movies":[{"url":"https://yts.mx/movies/x","title":"Film","title_long":"Film (2020)","torrents":[
 {"url":"https://yts.mx/torrent/download/AB","hash":"ABCDEF0123456789ABCDEF0123456789ABCDEF01","quality":"1080p","type":"web","seeds":50,"peers":4,"size_bytes":2000000000,"date_uploaded":"2020-05-01 10:00:00","date_uploaded_unix":1588327200}]}]}}
""", "YTS");
    Check(yts.Count == 1 && yts[0].Name == "Film (2020) [1080p web]" && yts[0].Kind == "movies" && yts[0].Size == 2000000000, "torrent search: YTS answer");
    var csv = TorrentSearch.ParseTorrentsCsv("""{"torrents":[{"infohash":"abcdef0123456789abcdef0123456789abcdef01","name":"Show.S02E05.1080p.WEB","size_bytes":900,"created_unix":1600000000,"seeders":7,"leechers":2}],"next":null}""", "CSV");
    Check(csv.Count == 1 && csv[0].Kind == "tv" && csv[0].Peers == 2, "torrent search: Torrents-CSV answer (series from the name)");
    var kn = TorrentSearch.ParseKnaben("""{"total":{"value":2},"hits":[{"title":"Program Pro v5.2 x64","bytes":5000,"seeders":30,"peers":1,"date":"2024-01-02T03:04:05","magnetUrl":"magnet:?xt=urn:btih:abc","categoryId":[4002000],"tracker":"1337x","details":"https://x/1"},{"title":"x","bytes":1,"seeders":1,"peers":1,"magnetUrl":"magnet:?xt=urn:btih:abd","categoryId":[5001000]}]}""", "Knaben");
    Check(kn.Count == 1 && kn[0].Kind == "software" && kn[0].Source == "Knaben · 1337x" && kn[0].PageUrl == "https://x/1", "torrent search: Knaben answer");
    var ia = TorrentSearch.ParseArchive("""{"response":{"numFound":1,"docs":[{"identifier":"old-game","title":"Old Game","item_size":12345,"mediatype":"software","publicdate":"2015-01-01T00:00:00Z"}]}}""", "Archive");
    Check(ia.Count == 1 && ia[0].Link == "https://archive.org/download/old-game/old-game_archive.torrent" && ia[0].Kind == "software", "torrent search: Internet Archive answer");
    var rss = TorrentSearch.ParseRss("""
<rss xmlns:nyaa="https://nyaa.si/xmlns/nyaa" version="2.0"><channel><item><title>[Group] Anime - 01 [1080p]</title><link>https://nyaa.si/download/1.torrent</link><guid>https://nyaa.si/view/1</guid>
<pubDate>Mon, 01 Jan 2024 00:00:00 -0000</pubDate><nyaa:seeders>33</nyaa:seeders><nyaa:leechers>3</nyaa:leechers><nyaa:infoHash>abc</nyaa:infoHash><nyaa:size>1.5 GiB</nyaa:size><nyaa:trusted>Yes</nyaa:trusted></item></channel></rss>
""", "Nyaa");
    Check(rss.Count == 1 && rss[0].Seeds == 33 && rss[0].Size == (long)(1.5 * 1024 * 1024 * 1024) && rss[0].Link.EndsWith("1.torrent") && rss[0].Trusted, "torrent search: RSS (Nyaa) answer");
    var torznab = TorrentSearch.ParseRss("""
<rss xmlns:torznab="http://torznab.com/schemas/2015/feed"><channel><item><title>Movie 2021 2160p</title><link>http://jackett/dl/1</link>
<torznab:attr name="seeders" value="12"/><torznab:attr name="size" value="777"/><torznab:attr name="magneturl" value="magnet:?xt=urn:btih:fff"/></item></channel></rss>
""", "Jackett");
    Check(torznab.Count == 1 && torznab[0].Seeds == 12 && torznab[0].Size == 777 && torznab[0].Link.StartsWith("magnet:") && torznab[0].Kind == "movies", "torrent search: Torznab (Jackett) answer");
    Check(TorrentSearch.Classify("Cool Program 2024 v1.2.3 Portable", null) == "software" && TorrentSearch.Classify("Some Series Season 3 Complete", null) == "tv"
          && TorrentSearch.Classify("Artist - Album (2019) FLAC", null) == "music", "torrent search: kind from the name");
    Check(TorrentSearch.HasAllWords("The.Matrix.1999.1080p", "the matrix") && !TorrentSearch.HasAllWords("The Lion King 2019", "the matrix")
          && TorrentSearch.Expand("https://x/{qw}/", "the matrix") == "https://x/matrix/", "torrent search: all searched words, longest word in the address");
    var srcs = TorrentSearch.Defaults();
    var added = TorrentSearch.Merge(srcs, [new TorrentSource { Id = "new", Name = "New", Type = "rss", Urls = ["https://n/?q={q}"] }, new TorrentSource { Id = "yts", Name = "YTS", Type = "yts", Urls = ["https://yts.example"] }]);
    Check(added == 1 && srcs.Single(x => x.Id == "yts").Urls.Contains("https://yts.example") && srcs.Any(x => x.Id == "new"), "torrent search: new sources and new addresses from the online list");

    // the real sites (reported only: a site being down must not stop the build)
    var live = new System.Collections.Concurrent.ConcurrentBag<string>();
    using (var lcts = new CancellationTokenSource(TimeSpan.FromSeconds(100)))
    {
        try
        {
            var sources = TorrentSearch.Defaults();
            var firstOf = new System.Collections.Concurrent.ConcurrentDictionary<string, TorrentResult>();
            foreach (var word in new[] { "ubuntu", "big buck bunny", "the matrix" })
                await TorrentSearch.SearchAsync(word, sources, (src, res, err) =>
                {
                    if (res is { Count: > 0 }) firstOf.TryAdd(src.Id, res[0]);
                    live.Add($"[{word}] {src.Name}: {(res is null ? "error " + err : res.Count + " results" + (res.Count > 0 ? $" — first: {res[0].Name} | {res[0].Size} bytes | {res[0].Seeds} seeds | {res[0].Kind} | {res[0].Date:yyyy-MM-dd} | {res[0].Link[..Math.Min(70, res[0].Link.Length)]} | {res[0].PageUrl}" : ""))}");
                }, lcts.Token);
            if (firstOf.TryGetValue("1337x", out var x))
                live.Add("1337x magnet from its page: " + (await TorrentSearch.ResolveAsync(x, sources, lcts.Token))?[..60]);
            else live.Add("1337x magnet from its page: no result to try");
            // a magnet link's file list, fetched from the people sharing it (what the add window shows before downloading)
            Torrents.SettingsOverride = null; // the real engine (internet, DHT), not the test one from above
            await Torrents.ShutdownAsync();
            foreach (var mag in firstOf.Values.Where(r => r.Link.StartsWith("magnet:") && r.Seeds > 5).OrderByDescending(r => r.Seeds).Take(3))
            {
                try
                {
                    using var mcts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                    var mtimer = System.Diagnostics.Stopwatch.StartNew();
                    var file = await Torrents.FetchMetadataAsync(mag.Link, mcts.Token);
                    var sum = Torrents.Read(file);
                    live.Add($"magnet file list: {mag.Name} ({mag.Seeds} seeds) → {sum?.Files.Count} files, {sum?.Size} bytes in {mtimer.Elapsed.TotalSeconds:0}s");
                    break;
                }
                catch (Exception e) { live.Add($"magnet file list: {mag.Name} ({mag.Seeds} seeds) → {e.GetType().Name} {e.Message}"); }
            }
        }
        catch (Exception e) { live.Add("search stopped: " + e.Message); }
    }
    foreach (var l in live.OrderBy(x => x)) Console.WriteLine("LIVE torrent search " + l);
    Check(live.Any(l => l.Contains(" results") && !l.Contains(": 0 results")), "torrent search: at least one real site answers");
}

// Suno: song page / sound address → the MP3 file; the name from the page.
Check(Suno.FileUrl("https://suno.com/song/A616F223-4ad3-4699-a953-a83d9a0e0411?sh=x") == "https://cdn1.suno.ai/a616f223-4ad3-4699-a953-a83d9a0e0411.mp3"
    && Suno.FileUrl("https://audiopipe.suno.ai/?item_id=a616f223-4ad3-4699-a953-a83d9a0e0411") == "https://cdn1.suno.ai/a616f223-4ad3-4699-a953-a83d9a0e0411.mp3"
    && Suno.FileUrl("https://suno.com/create") is null && Suno.FileUrl("https://notsuno.com/song/a616f223-4ad3-4699-a953-a83d9a0e0411") is null, "Suno: song id → cdn1 MP3");
Check(Suno.VideoUrl("https://cdn1.suno.ai/a616f223-4ad3-4699-a953-a83d9a0e0411.mp3") == "https://cdn1.suno.ai/a616f223-4ad3-4699-a953-a83d9a0e0411.mp4", "Suno: the song's public video");
Check(Suno.NameFromPage("<meta property=\"og:title\" content=\"Super Mario Bros Theme (Ibrata2) | Suno\">") == "Super Mario Bros Theme (Ibrata2)"
    && Suno.NameFromPage("<title>أغنية &amp; لحن</title>") == "أغنية & لحن" && Suno.NameFromPage("<title>Suno</title>") is null, "Suno: song name from the page");
// Pinterest albums: board links, and the best file of each pin.
Check(Pinterest.IsBoardLink("https://www.pinterest.com/mashal0407/cool-diys/") && Pinterest.IsBoardLink("https://ca.pinterest.com/fudohub/videos")
    && Pinterest.IsBoardLink("https://www.pinterest.co.uk/user/board/section-one/?invite=1")
    && !Pinterest.IsBoardLink("https://www.pinterest.com/pin/123456/") && !Pinterest.IsBoardLink("https://www.pinterest.com/user/")
    && !Pinterest.IsBoardLink("https://www.pinterest.com/user/_saved/") && !Pinterest.IsBoardLink("https://www.pinterest.com/search/pins/?q=cats")
    && Pinterest.Parse("https://ca.pinterest.com/fudohub/videos/")!.Value == ("https://ca.pinterest.com", "fudohub", "videos", null)
    && Pinterest.Parse("https://www.pinterest.co.uk/user/board/section-one/")!.Value.Section == "section-one", "Pinterest: board links");
{
    using var pins = JsonDocument.Parse("""
    [
      {"type":"pin","id":"111","title":"Knitting DIY","images":{"orig":{"url":"https://i.pinimg.com/originals/dd/d7/0e/ddd7.png","width":736}},
       "videos":{"video_list":{"V_HLSV4":{"url":"https://v1.pinimg.com/videos/mc/hls/85/a.m3u8","width":720},"V_720P":{"url":"https://v1.pinimg.com/videos/mc/720p/85/a.mp4","width":720},"V_HLSV3_MOBILE":{"url":"https://v1.pinimg.com/x.m3u8","width":240}}}},
      {"type":"pin","id":"222","title":"","grid_title":"","images":{"236x":{"url":"https://i.pinimg.com/236x/aa/b.jpg","width":236},"orig":{"url":"https://i.pinimg.com/originals/aa/b.jpg","width":1200}}},
      {"type":"pin","id":"333","title":"Only HLS","videos":{"video_list":{"V_HLSV4":{"url":"https://v1.pinimg.com/hls/c.m3u8","width":1080},"V_720P":{"url":"https://v1.pinimg.com/720p/c.mp4","width":720}}}},
      {"type":"pin","id":"444","title":"Carousel","carousel_data":{"carousel_slots":[{"id":"1","images":{"345x":{"url":"https://i.pinimg.com/345x/01/x.jpg"}}},{"id":"2","images":{"345x":{"url":"https://i.pinimg.com/345x/02/y.png"}}}]}},
      {"type":"story","id":"555"}
    ]
    """);
    var media = pins.RootElement.EnumerateArray().SelectMany(p => Pinterest.FromPin(p, "https://www.pinterest.com", null)).ToList();
    Check(media.Count == 5 && media[0] is { IsVideo: true, Hls: false, Extension: ".mp4", Name: "Knitting DIY" } && media[0].Url.EndsWith("/720p/85/a.mp4")
        && media[1] is { IsVideo: false, Extension: ".jpg", Name: "Pinterest 222" } && media[1].Url.Contains("/originals/")
        && media[2] is { IsVideo: true, Hls: true } && media[2].Url.EndsWith("c.m3u8")
        && media[3].Url == "https://i.pinimg.com/originals/01/x.jpg" && media[4].Extension == ".png" && media[0].PinUrl == "https://www.pinterest.com/pin/111/",
        $"Pinterest: original pictures, best videos, carousels ({media.Count})");
}
// A plain file through yt-dlp (sites that refuse download programs): saved under its real name, byte for byte.
{
    var info2 = await YtDlp.GetInfoAsync($"{baseUrl}/noranges.bin", new RequestInfo(), CancellationToken.None);
    var dir2 = Path.Combine(Path.GetTempPath(), "exact-" + Guid.NewGuid().ToString("N")[..6]);
    var exe = new DownloadItem { Kind = DownloadKind.Media, Url = $"{baseUrl}/noranges.bin", FileName = "IBRA_DRIVE.exe", FormatSpec = "best", ExactName = true, Folder = dir2 };
    var exePath = await YtDlp.DownloadAsync(exe, 4, 0, _ => { }, CancellationToken.None);
    Check(info2.Site == "Generic" && info2.Options.Where(o => !o.AudioOnly).All(o => o.Ext == "unknown_video") && Path.GetFileName(exePath) == "IBRA_DRIVE.exe" && Sha(exePath) == Sha(Path.Combine(data, "small.bin")),
        $"plain file through yt-dlp keeps its name: {Path.GetFileName(exePath)} ({info2.Site}, {string.Join(",", info2.Options.Select(o => o.Ext))})");
}
Check(FileNames.ExtFromBytes("MZ\u0090\0"u8) == "exe" && FileNames.ExtFromBytes(new byte[] { 0, 0, 0, 0x20, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m' }) == "mp4"
    && FileNames.ExtFromBytes("PK\u0003\u0004"u8) == "zip" && FileNames.ExtFromBytes("hello"u8) is null, "file type from its first bytes (exe, mp4, zip)");
// Live (CI only, never fails the build: Pinterest may limit servers): read a real public board.
if (Environment.GetEnvironmentVariable("IBDM_LIVE") == "1")
{
    try
    {
        var albumDir = Path.Combine(Path.GetTempPath(), "album-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(albumDir);
        var album = new DownloadItem { Kind = DownloadKind.Album, Url = "https://ca.pinterest.com/mashal0407/cool-diys/", Folder = albumDir, FileName = "cool diys.zip", AlbumZip = true };
        await Pinterest.DownloadAlbumAsync(album, new SpeedLimiter(), CancellationToken.None);
        using var z = System.IO.Compression.ZipFile.OpenRead(album.FullPath);
        Console.WriteLine($"LIVE  Pinterest album → ZIP {new FileInfo(album.FullPath).Length} bytes, {z.Entries.Count} files: {string.Join(" | ", z.Entries.Select(e => e.FullName))}; folder left: {Directory.Exists(Path.Combine(albumDir, "cool diys"))}; {album.Quality}");
    }
    catch (Exception e) { Console.WriteLine($"LIVE  Pinterest album: {e.GetType().Name} {e.Message}"); }
    foreach (var u in new[] { "https://cdn1.suno.ai/e26bb25f-5af0-4c7a-bb87-9de814048b63.mp3", "https://cdn1.suno.ai/e26bb25f-5af0-4c7a-bb87-9de814048b63.mp4" })
    {
        var pr = await Http.ProbeAsync(u, new RequestInfo { Referrer = "https://suno.com/" });
        Console.WriteLine($"LIVE  Suno {u}: {pr.Error ?? "ok"} {pr.Size} bytes {pr.ContentType}");
    }
    foreach (var link in new[] { "https://ca.pinterest.com/mashal0407/cool-diys/", "https://ca.pinterest.com/fudohub/videos/" })
    {
        try
        {
            var board = await Pinterest.GetBoardAsync(Http.Client, link, CancellationToken.None);
            var files = await Pinterest.GetMediaAsync(Http.Client, board);
            Console.WriteLine($"LIVE  Pinterest {link}: «{board.Name}» by {board.Owner}, {board.PinCount} pins → {files.Count} files ({files.Count(f => f.IsVideo)} videos, {files.Count(f => f.Hls)} streams); first: {files.FirstOrDefault()?.Url}");
            var probe = await Http.ProbeAsync(files[0].Url, new RequestInfo { Referrer = board.Root + "/" });
            Console.WriteLine($"LIVE  first file: {probe.Error ?? "ok"} {probe.Size} bytes {probe.ContentType}");
        }
        catch (Exception e) { Console.WriteLine($"LIVE  Pinterest {link}: {e.GetType().Name} {e.Message}"); }
    }
}
Console.WriteLine(failures == 0 ? "\nALL PASSED" : $"\n{failures} FAILED");
try { Directory.Delete(work, true); } catch (Exception) { }
return failures == 0 ? 0 : 1;
