using System.Net;
using MonoTorrent;
using MonoTorrent.Client;

namespace IbdmPro.Core;

/// <summary>One file inside a torrent (shown in the torrent window so the person can pick what to download).</summary>
public sealed record TorrentFileEntry(string Path, long Length);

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
        return new TorrentSummary(t.Name, t.Size, t.InfoHashes.V1OrV2.ToHex(),
            t.Files.Select(f => new TorrentFileEntry(f.Path.ToString(), f.Length)).ToList());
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
        Directory.CreateDirectory(FilesDir);
        var path = Path.Combine(FilesDir, link.InfoHashes.V1OrV2.ToHex() + ".torrent");
        if (File.Exists(path) && Torrent.TryLoad(path, out _)) return path;
        var engine = await EngineAsync();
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
