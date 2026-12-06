namespace IbdmPro.Core;

/// <summary>Moving or copying a finished download somewhere else (the desktop, another folder), and finding it again
/// after it was dragged out of the app — so the list keeps pointing at the file.</summary>
public static class FileTransfer
{
    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Moves (the list then points at the new place) or copies the file (or a torrent's folder) into a folder.
    /// A file of the same name there is never replaced: the copy gets "name (2).ext". Returns the new full path.</summary>
    public static string Transfer(DownloadItem item, string folder, bool move, DownloadManager manager)
    {
        var from = item.FullPath;
        if (!Exists(from)) throw new FileNotFoundException(L.T("الملف غير موجود"), from);
        Directory.CreateDirectory(folder);
        if (string.Equals(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(item.Folder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return from; // already there
        var to = FileNames.Unique(Path.Combine(folder, item.FileName));
        if (Directory.Exists(from))
        {
            if (move)
            {
                try { Directory.Move(from, to); }
                catch (IOException) { CopyDir(from, to); Directory.Delete(from, true); } // another drive
            }
            else CopyDir(from, to);
        }
        else if (move) File.Move(from, to);
        else File.Copy(from, to);
        if (move)
        {
            item.Folder = folder;
            item.FileName = Path.GetFileName(to);
            manager.Save();
        }
        Log.Write($"{(move ? "moved" : "copied")} {from} -> {to}");
        return to;
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>The places a dragged file most likely went.</summary>
    public static List<string> CommonFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<string>
        {
            Desktop,
            Path.Combine(home, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            home,
        };
        return list.Where(d => d.Length > 0 && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>After a drag: the items whose file is no longer where the list says were moved. Looks for each one
    /// (same name, same size) in the given folders and points the item there. Returns how many were found.</summary>
    public static int Relocate(IEnumerable<DownloadItem> items, IEnumerable<string> folders, DownloadManager manager)
    {
        var found = 0;
        var dirs = folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var i in items)
        {
            if (Exists(i.FullPath)) continue;
            // same name and size first; then same name only (a video's size is only known roughly)
            var d = dirs.FirstOrDefault(d => Directory.Exists(Path.Combine(d, i.FileName))
                    || (File.Exists(Path.Combine(d, i.FileName)) && (i.TotalBytes <= 0 || new FileInfo(Path.Combine(d, i.FileName)).Length == i.TotalBytes)))
                ?? dirs.FirstOrDefault(d => File.Exists(Path.Combine(d, i.FileName)) && File.GetLastWriteTimeUtc(Path.Combine(d, i.FileName)) > DateTime.UtcNow.AddDays(-30));
            if (d is null) continue;
            Log.Write($"dragged out: {i.FullPath} is now in {d}");
            i.Folder = d;
            found++;
        }
        if (found > 0) manager.Save();
        return found;
    }
}
