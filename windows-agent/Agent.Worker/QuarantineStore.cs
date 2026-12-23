using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

public sealed class QuarantineItem
{
    public string Id { get; set; } = "";
    public string RequestId { get; set; } = "";
    public string FileName { get; set; } = "";
    public string OriginalPath { get; set; } = "";
    public string QuarantinePath { get; set; } = "";
    public string? Sha256 { get; set; }
    // PENDING: held. APPROVED: released (password, IT or allowed extension) but not back on disk yet.
    // RESTORED: back at RestoredPath, verified. REJECTED: stays held.
    public string Status { get; set; } = "PENDING";
    public long Size { get; set; }
    public DateTime? HeldAt { get; set; }
    public string? RestoredPath { get; set; }
    public DateTime? RestoredAt { get; set; }
    public string? RestoreError { get; set; }
}

public static class QuarantineStore
{
    public static string Root { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TIC-IT-Resource-Agent");
    public static string QuarantineDir => Path.Combine(Root, "Quarantine");
    public static string PendingFile => Path.Combine(Root, "pending.json");
    public static string AllowedFile => Path.Combine(Root, "allowed.json");
    private static readonly object Gate = new();
    private static bool _ready;
    private static bool _hardenAcl = true;

    // Tests point the store at a temporary folder, left with normal permissions so the test user can work in it.
    internal static void UseRoot(string root)
    {
        lock (Gate) { Root = root; _ready = false; _hardenAcl = false; }
    }

    public static void EnsureReady()
    {
        lock (Gate)
        {
            // Rewriting ACLs (and their inheritance) on every Load/Save was expensive; do the setup once.
            if (_ready && Directory.Exists(QuarantineDir)) return;
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(QuarantineDir);
            if (_hardenAcl) HardenAcl();
            if (!File.Exists(PendingFile)) File.WriteAllText(PendingFile, "[]");
            if (!File.Exists(AllowedFile)) File.WriteAllText(AllowedFile, "[]");
            _ready = true;
        }
    }

    private static void HardenAcl()
    {
        try
        {
            var root = new DirectoryInfo(Root);
            var rootAcl = root.GetAccessControl();
            rootAcl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            root.SetAccessControl(rootAcl);
        }
        catch { }
        try
        {
            var dir = new DirectoryInfo(QuarantineDir);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            dir.SetAccessControl(security);
        }
        catch
        {
            // ACL hardening is best-effort on lab machines.
        }
    }

    public static bool IsAllowed(string? sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256)) return false;
        lock (Gate)
        {
            EnsureReady();
            try
            {
                var hashes = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(AllowedFile)) ?? new();
                return hashes.Contains(sha256, StringComparer.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    public static void Allow(string? sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256)) return;
        lock (Gate)
        {
            EnsureReady();
            List<string> hashes;
            try { hashes = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(AllowedFile)) ?? new(); }
            catch { hashes = new(); }
            if (!hashes.Contains(sha256, StringComparer.OrdinalIgnoreCase)) hashes.Add(sha256);
            WriteAtomic(AllowedFile, JsonSerializer.Serialize(hashes));
        }
    }

    public static List<QuarantineItem> Load()
    {
        lock (Gate)
        {
            EnsureReady();
            return Read();
        }
    }

    // The whole read-change-write runs under one lock, so DownloadMonitor and FileGateService cannot overwrite each
    // other's changes. The file is written only when change returns true.
    public static void Update(Func<List<QuarantineItem>, bool> change)
    {
        lock (Gate)
        {
            EnsureReady();
            var items = Read();
            if (change(items)) WriteAtomic(PendingFile, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    // A read failure must not look like an empty queue (the next write would erase it), so I/O errors throw.
    // An unreadable list is set aside, not overwritten; Reconcile lists its quarantined files again.
    private static List<QuarantineItem> Read()
    {
        var text = File.ReadAllText(PendingFile);
        if (string.IsNullOrWhiteSpace(text)) return new();
        try { return JsonSerializer.Deserialize<List<QuarantineItem>>(text) ?? new(); }
        catch (JsonException)
        {
            File.Copy(PendingFile, PendingFile + ".broken-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
            return new();
        }
    }

    // Write a temporary file, then swap it in, so the popup never reads a half-written list. The swap is retried
    // briefly in case a reader (an older popup) holds the file without delete sharing.
    private static void WriteAtomic(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content);
        for (var attempt = 1; ; attempt++)
        {
            try { File.Move(temp, path, true); return; }
            catch (IOException) when (attempt < 5) { Thread.Sleep(50 * attempt); }
            catch (UnauthorizedAccessException) when (attempt < 5) { Thread.Sleep(50 * attempt); }
        }
    }

    private static string PublicDownloads => Path.Combine(Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments))!, "Downloads");

    // Run at start-up, before watching: matches the quarantine folder against the list after a crash or power loss.
    // - held but the move never happened: finish the hold (only when the file is still the one recorded);
    // - released and already moved back before the status was saved: mark it restored;
    // - no copy anywhere: keep the entry and say so, never drop it;
    // - a quarantined file nobody lists (older agents dropped entries when a restore failed): list it again as held,
    //   to be returned to Public Downloads, because its original folder is unknown.
    public static List<string> Reconcile()
    {
        var notes = new List<string>();
        Update(items =>
        {
            var changed = false;
            foreach (var x in items.Where(i => i.Status is "PENDING" or "APPROVED"))
            {
                if (File.Exists(x.QuarantinePath)) continue;
                if (x.Status == "PENDING" && FileRestore.Matches(x.OriginalPath, x))
                {
                    try { File.Move(x.OriginalPath, x.QuarantinePath); notes.Add("Finished holding " + x.OriginalPath); }
                    catch (Exception ex) { x.RestoreError = "Không giữ được tệp: " + ex.Message; notes.Add("Cannot finish holding " + x.OriginalPath + ": " + ex.Message); }
                    changed = true;
                    continue;
                }
                var restored = FileRestore.FindRestored(x);
                if (restored != null)
                {
                    x.Status = "RESTORED"; x.RestoredPath = restored; x.RestoredAt = DateTime.Now; x.RestoreError = null;
                    notes.Add("Already restored " + restored);
                    changed = true;
                }
                else if (x.RestoreError != FileRestore.MissingCopy)
                {
                    x.RestoreError = FileRestore.MissingCopy;
                    notes.Add("Quarantine copy missing for " + x.FileName);
                    changed = true;
                }
            }
            var listed = items.Select(i => i.QuarantinePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(QuarantineDir))
            {
                if (listed.Contains(file)) continue;
                var name = Path.GetFileName(file);
                var cut = name.IndexOf('_');
                var hasId = cut == 32 && name[..cut].All(Uri.IsHexDigit);
                var fileName = hasId ? name[(cut + 1)..] : name;
                items.Add(new QuarantineItem
                {
                    Id = hasId ? name[..cut] : Guid.NewGuid().ToString("N"),
                    FileName = fileName,
                    OriginalPath = Path.Combine(PublicDownloads, fileName),
                    QuarantinePath = file,
                    Size = new FileInfo(file).Length,
                    HeldAt = File.GetLastWriteTime(file),
                    Status = "PENDING",
                });
                notes.Add("Listed unlisted quarantined file " + name + "; it will be returned to " + PublicDownloads);
                changed = true;
            }
            return changed;
        });
        return notes;
    }
}
