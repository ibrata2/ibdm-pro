using System.Net;
using MonoTorrent;
using MonoTorrent.Client;

namespace IbdmPro.Core;

/// <summary>One file inside a torrent (shown in the torrent window so the person can pick what to download).
/// <see cref="Index"/> is its place in the torrent (the order a magnet link's so= counts in).</summary>
public sealed record TorrentFileEntry(string Path, long Length, int Index = -1);

/// <summary>What a .torrent file holds: its name, size and files.</summary>
public sealed record TorrentSummary(string Name, long Size, string InfoHash, IReadOnlyList<TorrentFileEntry> Files);

/// <summary>Torrents, like uTorrent: .torrent files and magnet links, downloaded from many people at once (with DHT,
/// peer exchange and local peers), resumed after a restart, and shared back while downloading (and after, when
/// the person wants). One engine for the whole app.</summary>
public static class Torrents
{
    private static ClientEngine? _engine;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static string CacheDir => Path.Combine(Paths.AppData, "torrents");
    /// <summary>Saved copies of the .torrent files the person added (the original may be in a temporary folder).</summary>
    public static string FilesDir => Path.Combine(CacheDir, "files");

    public static bool IsMagnet(string s) => s.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase);
    public static bool IsTorrentFile(string s) => s.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tests use their own engine settings (ports on this computer only, no DHT).</summary>
    public static EngineSettings? SettingsOverride { get; set; }

    public static async Task<ClientEngine> EngineAsync()
    {
        if (_engine is not null) return _engine;
        await Gate.WaitAsync();
        try
        {
            if (_engine is not null) return _engine;
            var port = Settings.Current.TorrentPort is > 0 and < 65536 ? Settings.Current.TorrentPort : 51413;
            var settings = SettingsOverride ?? new EngineSettingsBuilder
            {
                CacheDirectory = CacheDir,
                AllowPortForwarding = true,
                AllowLocalPeerDiscovery = true,
                AutoSaveLoadDhtCache = true,
                AutoSaveLoadFastResume = true,
                AutoSaveLoadMagnetLinkMetadata = true,
                ListenEndPoints = new Dictionary<string, IPEndPoint> { ["ipv4"] = new(IPAddress.Any, port), ["ipv6"] = new(IPAddress.IPv6Any, port) },
                DhtEndPoint = new IPEndPoint(IPAddress.Any, port),
            }.ToSettings();
            Directory.CreateDirectory(CacheDir);
            _engine = new ClientEngine(settings);
            return _engine;
        }
        finally { Gate.Release(); }
    }

    /// <summary>Name, size and files of a .torrent file; null when it isn't one.</summary>
    public static TorrentSummary? Read(string path)
    {
        if (!Torrent.TryLoad(path, out var t)) return null;
        return Summary(t);
    }

    private static TorrentSummary Summary(Torrent t) =>
        new(t.Name, t.Size, t.InfoHashes.V1OrV2.ToHex(),
            t.Files.OrderBy(f => f.OffsetInTorrent).Select((f, i) => new TorrentFileEntry(f.Path.ToString(), f.Length, i)).ToList());

    /// <summary>The code (info hash) of a magnet link, or null.</summary>
    public static string? MagnetHash(string magnet) =>
        MagnetLink.TryParse(magnet, out var m) ? m.InfoHashes.V1OrV2.ToHex() : null;

    /// <summary>The files a magnet link asks for with so= (like "so=5,18" or "so=0-3,7"), by their place in the
    /// torrent; null when it doesn't ask for particular files.</summary>
    public static HashSet<int>? MagnetSelectOnly(string magnet)
    {
        var q = magnet.IndexOf('?');
        if (q < 0) return null;
        foreach (var part in magnet[(q + 1)..].Split('&'))
        {
            if (!part.StartsWith("so=", StringComparison.OrdinalIgnoreCase)) continue;
            var set = new HashSet<int>();
            foreach (var piece in Uri.UnescapeDataString(part[3..]).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var dash = piece.IndexOf('-');
                if (dash > 0 && int.TryParse(piece[..dash], out var a) && int.TryParse(piece[(dash + 1)..], out var b) && a <= b && b - a < 100000)
                    for (var i = a; i <= b; i++) set.Add(i);
                else if (int.TryParse(piece, out var one)) set.Add(one);
            }
            return set.Count > 0 ? set : null;
        }
        return null;
    }

    /// <summary>The files of a torrent already in the list: from its saved .torrent file, or from the file list the
    /// engine already got for it. Null when the list hasn't come from the network yet (a magnet link).</summary>
    public static TorrentSummary? FilesOf(DownloadItem item)
    {
        if (!IsMagnet(item.Url) && File.Exists(item.Url) && Read(item.Url) is { } fromFile) return fromFile;
        var hash = item.TorrentHash ?? (IsMagnet(item.Url) ? MagnetHash(item.Url) : null);
        if (hash is null) return null;
        var saved = SavedMetadata(hash);
        return saved is null ? null : Read(saved);
    }

    /// <summary>A .torrent with this code that the app already has: fetched in the add window, or saved by the engine
    /// while downloading the torrent.</summary>
    private static string? SavedMetadata(string hash)
    {
        var mine = Path.Combine(FilesDir, hash + ".torrent");
        if (File.Exists(mine) && Torrent.TryLoad(mine, out _)) return mine;
        if (_engine is not null)
        {
            var m = _engine.Torrents.FirstOrDefault(t => string.Equals(t.InfoHashes.V1OrV2.ToHex(), hash, StringComparison.OrdinalIgnoreCase));
            if (m is { HasMetadata: true } && File.Exists(m.MetadataPath) && Torrent.TryLoad(m.MetadataPath, out _)) return m.MetadataPath;
        }
        var metaDir = Path.Combine(CacheDir, "metadata");
        if (Directory.Exists(metaDir))
            foreach (var f in Directory.EnumerateFiles(metaDir, "*.torrent"))
                if (Path.GetFileNameWithoutExtension(f).Equals(hash, StringComparison.OrdinalIgnoreCase) && Torrent.TryLoad(f, out _)) return f;
        return null;
    }

    /// <summary>Applies the item's chosen files (TorrentSkip) to the running torrent straight away: unticked files
    /// stop, ticked ones start. Does nothing when the torrent isn't running (it is applied when it starts).</summary>
    public static async Task ApplySelectionAsync(DownloadItem item)
    {
        if (_engine is null) return;
        var manager = Find(_engine, item);
        if (manager is not { HasMetadata: true }) return;
        var skip = new HashSet<string>(item.TorrentSkip ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var f in manager.Files)
        {
            var off = skip.Contains(f.Path.ToString());
            if (off != (f.Priority == Priority.DoNotDownload))
                await manager.SetFilePriorityAsync(f, off ? Priority.DoNotDownload : Priority.Normal);
        }
    }

    /// <summary>Keeps a copy of a .torrent file in the app's folder; returns its new path.</summary>
    public static string Keep(string path)
    {
        Directory.CreateDirectory(FilesDir);
        var full = Path.GetFullPath(path);
        if (full.StartsWith(Path.GetFullPath(FilesDir), StringComparison.OrdinalIgnoreCase)) return full;
        var to = FileNames.Unique(Path.Combine(FilesDir, Path.GetFileName(path)));
        File.Copy(full, to);
        return to;
    }

    /// <summary>Gets a magnet link's file list (name, size, every file) from the people sharing it, before downloading,
    /// so the files to download can be chosen. Saved as a .torrent named by its code; returns its path.</summary>
    public static async Task<string> FetchMetadataAsync(string magnet, CancellationToken ct)
    {
        var link = MagnetLink.Parse(magnet);
        var hash = link.InfoHashes.V1OrV2.ToHex();
        Directory.CreateDirectory(FilesDir);
        var path = Path.Combine(FilesDir, hash + ".torrent");
        if (File.Exists(path) && Torrent.TryLoad(path, out _)) return path;
        // a torrent already downloading has its file list: asking the network again fails ("already registered")
        if (SavedMetadata(hash) is { } have) { File.Copy(have, path, true); return path; }
        var engine = await EngineAsync();
        var running = engine.Torrents.FirstOrDefault(t => string.Equals(t.InfoHashes.V1OrV2.ToHex(), hash, StringComparison.OrdinalIgnoreCase));
        if (running is not null)
        {
            await running.WaitForMetadataAsync(ct);
            if (SavedMetadata(hash) is { } got) { File.Copy(got, path, true); return path; }
            throw new InvalidDataException(L.T("قائمة الملفات بعدها ما وصلت."));
        }
        var data = await engine.DownloadMetadataAsync(link, ct);
        var tmp = path + ".part";
        await File.WriteAllBytesAsync(tmp, data.ToArray(), ct);
        File.Move(tmp, path, true);
        return path;
    }

    /// <summary>The name a magnet link gives (dn=…), or its code.</summary>
    public static string MagnetName(string magnet) =>
        MagnetLink.TryParse(magnet, out var m) ? (m.Name is { Length: > 0 } n ? n : m.InfoHashes.V1OrV2.ToHex()) : "torrent";

    private static TorrentManager? Find(ClientEngine engine, DownloadItem item) =>
        engine.Torrents.FirstOrDefault(t => item.TorrentHash is not null && string.Equals(t.InfoHashes.V1OrV2.ToHex(), item.TorrentHash, StringComparison.OrdinalIgnoreCase));

    /// <summary>Downloads the torrent of <paramref name="item"/> (Url = magnet link or a saved .torrent file) into
    /// its folder. Progress is written to the item; returns when the chosen files are complete.</summary>
    public static async Task DownloadAsync(DownloadItem item, CancellationToken ct)
    {
        var engine = await EngineAsync();
        var s = Settings.Current;
        var manager = Find(engine, item);
        if (manager is null)
        {
            var ts = new TorrentSettingsBuilder
            {
                MaximumDownloadRate = s.SpeedLimitKBps > 0 ? s.SpeedLimitKBps * 1024 : 0,
                MaximumUploadRate = s.TorrentUploadKBps > 0 ? s.TorrentUploadKBps * 1024 : 0,
                CreateContainingDirectory = true,
            }.ToSettings();
            Directory.CreateDirectory(item.Folder);
            // the file list may still be being fetched for this torrent (the add window was just closed): wait for it to let go
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    manager = IsMagnet(item.Url)
                        ? await engine.AddAsync(MagnetLink.Parse(item.Url), item.Folder, ts)
                        : await engine.AddAsync(item.Url, item.Folder, ts);
                    break;
                }
                catch (TorrentException) when (attempt < 10) { await Task.Delay(1000, ct); }
            }
        }
        item.TorrentHash = manager.InfoHashes.V1OrV2.ToHex();
        await manager.StartAsync();
        try
        {
            if (!manager.HasMetadata)
            {
                item.Status = DownloadStatus.Processing;
                item.Phase = L.T("جاري جلب معلومات التورنت من الشبكة…");
                await manager.WaitForMetadataAsync(ct);
                item.Phase = null;
            }
            var torrent = manager.Torrent!;
            item.FileName = torrent.Name;
            // keep the file list, so the files can be chosen again later (even after a restart)
            try
            {
                var keep = Path.Combine(FilesDir, item.TorrentHash + ".torrent");
                if (!File.Exists(keep) && File.Exists(manager.MetadataPath)) { Directory.CreateDirectory(FilesDir); File.Copy(manager.MetadataPath, keep); }
            }
            catch (Exception e) { Log.Write($"torrent keep files: {e.Message}"); }
            var skip = new HashSet<string>(item.TorrentSkip ?? [], StringComparer.OrdinalIgnoreCase);
            foreach (var f in manager.Files)
                if (skip.Contains(f.Path.ToString()) != (f.Priority == Priority.DoNotDownload))
                    await manager.SetFilePriorityAsync(f, skip.Contains(f.Path.ToString()) ? Priority.DoNotDownload : Priority.Normal);
            var wanted = manager.Files.Where(f => f.Priority != Priority.DoNotDownload).ToList();
            item.TotalBytes = wanted.Sum(f => f.Length);
            item.Status = DownloadStatus.Downloading;

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                wanted = manager.Files.Where(f => f.Priority != Priority.DoNotDownload).ToList();
                item.TotalBytes = wanted.Sum(f => f.Length);
                long done = 0;
                foreach (var f in wanted) done += (long)(f.BitField.PercentComplete * f.Length / 100.0);
                item.Downloaded = Math.Min(done, item.TotalBytes);
                item.TorrentInfo = L.F("بذور {0} • نظراء {1} • رفع {2}/ث", manager.Peers.Seeds, manager.Peers.Leechs, Fmt.Size(manager.Monitor.UploadRate));
                if (manager.State == TorrentState.Error) throw new IOException(manager.Error?.Exception.Message ?? L.T("خطأ بالتورنت"));
                if (wanted.All(f => f.BitField.AllTrue)) break;
                await Task.Delay(700, ct);
            }
            item.Downloaded = item.TotalBytes;
            item.TorrentInfo = null;
            item.Seeding = s.TorrentSeedAfterDone;
            if (!s.TorrentSeedAfterDone) await manager.StopAsync();
        }
        catch (OperationCanceledException)
        {
            await manager.StopAsync();
            throw;
        }
    }

    /// <summary>Stops sharing a finished torrent (or forgets one that was removed from the list).</summary>
    public static async Task StopAsync(DownloadItem item, bool forget)
    {
        if (_engine is null || item.TorrentHash is null) return;
        var m = Find(_engine, item);
        if (m is null) return;
        try
        {
            if (m.State is not (TorrentState.Stopped or TorrentState.Stopping)) await m.StopAsync();
            if (forget) await _engine.RemoveAsync(m, RemoveMode.CacheDataOnly);
        }
        catch (Exception e) { Log.Write($"torrent stop: {e.Message}"); }
        item.Seeding = false;
    }

    /// <summary>Called when the app closes: stops every torrent cleanly (so the next start resumes quickly).</summary>
    public static async Task ShutdownAsync()
    {
        if (_engine is null) return;
        try { await _engine.StopAllAsync(TimeSpan.FromSeconds(5)); } catch (Exception e) { Log.Write($"torrent shutdown: {e.Message}"); }
        try { _engine.Dispose(); } catch (Exception) { }
        _engine = null; // a later torrent starts a fresh engine (with the settings of that moment)
    }
}
