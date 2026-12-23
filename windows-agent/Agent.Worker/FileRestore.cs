using System.Security.Cryptography;

// The one way a held file goes back to the user: device password, IT approval or its extension becoming allowed.
// Nothing already at the destination is touched; a taken name gets " (1)", " (2)"..., as Windows does. Success is
// reported only once the file is at the destination with the expected size and SHA-256. On failure the quarantine
// copy stays, so the restore can be retried.
public static class FileRestore
{
    public const string MissingCopy = "Thiếu bản cách ly";

    public static string Restore(QuarantineItem item)
    {
        var source = new FileInfo(item.QuarantinePath);
        if (!source.Exists) throw new FileNotFoundException(MissingCopy, item.QuarantinePath);
        var dir = Path.GetDirectoryName(item.OriginalPath);
        if (string.IsNullOrWhiteSpace(dir)) throw new InvalidOperationException("Không rõ thư mục gốc");
        Directory.CreateDirectory(dir);
        var size = source.Length;
        if (item.Sha256 != null && !HashEquals(source.FullName, item.Sha256)) throw new InvalidDataException("Bản cách ly không khớp SHA-256 đã ghi");
        var sameVolume = string.Equals(Path.GetPathRoot(source.FullName), Path.GetPathRoot(Path.GetFullPath(dir)), StringComparison.OrdinalIgnoreCase);

        foreach (var target in Candidates(item.OriginalPath))
        {
            if (File.Exists(target) || Directory.Exists(target)) continue;
            try
            {
                if (sameVolume) File.Move(source.FullName, target, false); // a rename: atomic, nothing copied
                else CopyThenMove(source.FullName, target, size, item.Sha256);
            }
            catch (IOException) when (File.Exists(target)) { continue; } // the name was taken meanwhile
            var restored = new FileInfo(target);
            if (!restored.Exists || restored.Length != size)
            {
                if (restored.Exists && sameVolume) File.Move(target, source.FullName, false);
                throw new InvalidDataException("Tệp sau khi khôi phục không đúng kích thước");
            }
            return target;
        }
        throw new IOException("Không tìm được tên trống trong " + dir);
    }

    // Across volumes (Downloads moved to D:), copy to a hidden temporary name next to the target, check it, then rename,
    // and only then delete the quarantine copy. A failed copy leaves the quarantine copy untouched.
    private static void CopyThenMove(string source, string target, long size, string? sha256)
    {
        var temp = Path.Combine(Path.GetDirectoryName(target)!, "." + Guid.NewGuid().ToString("N") + ".restoring");
        try
        {
            File.Copy(source, temp, false);
            if (new FileInfo(temp).Length != size || (sha256 != null && !HashEquals(temp, sha256)))
                throw new InvalidDataException("Bản sao sang ổ khác không khớp bản cách ly");
            File.Move(temp, target, false);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
        try { File.Delete(source); } catch { } // the user has the file; a leftover copy only costs space
    }

    private static IEnumerable<string> Candidates(string original)
    {
        yield return original;
        var dir = Path.GetDirectoryName(original)!;
        var name = Path.GetFileNameWithoutExtension(original);
        var ext = Path.GetExtension(original);
        for (var n = 1; n < 1000; n++) yield return Path.Combine(dir, $"{name} ({n}){ext}");
    }

    // After a crash between moving the file back and saving the status: the file is at one of the names it could
    // have been given. Only a SHA-256 match counts, so an unrelated file with the same name is never claimed.
    public static string? FindRestored(QuarantineItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Sha256) || string.IsNullOrWhiteSpace(item.OriginalPath)) return null;
        foreach (var path in Candidates(item.OriginalPath))
        {
            if (!File.Exists(path)) return null;
            if (Matches(path, item)) return path;
        }
        return null;
    }

    // Whether the file at path is the recorded download: SHA-256 when recorded, otherwise the size.
    public static bool Matches(string path, QuarantineItem item)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) return false;
        if (!string.IsNullOrWhiteSpace(item.Sha256)) return HashEquals(path, item.Sha256);
        return item.Size > 0 && fi.Length == item.Size;
    }

    private static bool HashEquals(string path, string sha256)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return string.Equals(Convert.ToHexString(SHA256.HashData(fs)), sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // Restores every released (APPROVED) file. One failure does not stop the others; the entry keeps its error and
    // is retried on the next call, and only a verified restore becomes RESTORED.
    public static void RestoreApproved(Action<string> log)
    {
        foreach (var item in QuarantineStore.Load().Where(x => x.Status == "APPROVED"))
        {
            string? path = null, error = null;
            try { path = Restore(item); log("Restored " + item.FileName + " to " + path); }
            catch (Exception ex) { error = ex.Message; }
            QuarantineStore.Update(items =>
            {
                var x = items.Find(i => i.Id == item.Id);
                if (x == null || x.Status != "APPROVED") return false;
                if (path != null) { x.Status = "RESTORED"; x.RestoredPath = path; x.RestoredAt = DateTime.Now; x.RestoreError = null; return true; }
                if (x.RestoreError == error) return false;
                log("Cannot restore " + item.FileName + ": " + error);
                x.RestoreError = error;
                return true;
            });
        }
        // Restored entries stay a day, so the popup and support can still see where each file went.
        QuarantineStore.Update(items => items.RemoveAll(x => x.Status == "RESTORED" && x.RestoredAt < DateTime.Now.AddDays(-1)) > 0);
    }
}
