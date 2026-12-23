using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

// P0-01 regression tests. Everything runs on real files in temporary folders: no mocks.
// The store is static, so these tests must not run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

public sealed class RestoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tic-restore-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _logs = new();

    public RestoreTests()
    {
        Directory.CreateDirectory(_dir);
        QuarantineStore.UseRoot(Path.Combine(_dir, "agent"));
        QuarantineStore.EnsureReady();
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static string Sha(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

    private QuarantineItem Held(string name, string content, string targetDir, string status = "APPROVED", bool withHash = true)
    {
        var id = Guid.NewGuid().ToString("N");
        var quarantine = Path.Combine(QuarantineStore.QuarantineDir, id + "_" + name);
        File.WriteAllText(quarantine, content);
        return new QuarantineItem
        {
            Id = id, FileName = name, OriginalPath = Path.Combine(targetDir, name), QuarantinePath = quarantine,
            Status = status, Size = Encoding.UTF8.GetByteCount(content), Sha256 = withHash ? Sha(content) : null, HeldAt = DateTime.Now,
        };
    }

    private static void List(params QuarantineItem[] items) => QuarantineStore.Update(list => { list.AddRange(items); return true; });
    private static QuarantineItem Stored(string id) => QuarantineStore.Load().Single(x => x.Id == id);

    private static FileSystemAccessRule DenyWrite(string dir) =>
        new(WindowsIdentity.GetCurrent().User!, FileSystemRights.WriteData | FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);

    private static void SetDeny(string dir, bool on)
    {
        var info = new DirectoryInfo(dir);
        var acl = info.GetAccessControl();
        if (on) acl.AddAccessRule(DenyWrite(dir)); else acl.RemoveAccessRule(DenyWrite(dir));
        info.SetAccessControl(acl);
    }

    [Fact]
    public void Two_files_with_the_same_name_both_survive_the_restore()
    {
        var downloads = Path.Combine(_dir, "Downloads");
        var a = Held("report.zip", "first download", downloads);
        var b = Held("report.zip", "second download, different bytes", downloads);
        var pathA = FileRestore.Restore(a);
        var pathB = FileRestore.Restore(b);
        Assert.Equal(Path.Combine(downloads, "report.zip"), pathA);
        Assert.Equal(Path.Combine(downloads, "report (1).zip"), pathB);
        Assert.Equal("first download", File.ReadAllText(pathA));
        Assert.Equal("second download, different bytes", File.ReadAllText(pathB));
    }

    [Fact]
    public void A_locked_file_at_the_destination_is_left_alone()
    {
        var downloads = Path.Combine(_dir, "Downloads");
        Directory.CreateDirectory(downloads);
        var mine = Path.Combine(downloads, "setup.exe");
        File.WriteAllText(mine, "the user's own file");
        var held = Held("setup.exe", "held download", downloads);
        string restored;
        using (new FileStream(mine, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) restored = FileRestore.Restore(held);
        Assert.Equal(Path.Combine(downloads, "setup (1).exe"), restored);
        Assert.Equal("the user's own file", File.ReadAllText(mine));
        Assert.Equal("held download", File.ReadAllText(restored));
    }

    [Fact]
    public void A_missing_quarantine_copy_is_an_error_not_a_success()
    {
        var held = Held("a.zip", "content", Path.Combine(_dir, "Downloads"));
        File.Delete(held.QuarantinePath);
        Assert.Throws<FileNotFoundException>(() => FileRestore.Restore(held));
    }

    [Fact]
    public void A_folder_without_write_permission_keeps_the_quarantine_copy()
    {
        var downloads = Path.Combine(_dir, "Downloads");
        Directory.CreateDirectory(downloads);
        var held = Held("a.zip", "content", downloads);
        SetDeny(downloads, true);
        try { Assert.ThrowsAny<UnauthorizedAccessException>(() => FileRestore.Restore(held)); }
        finally { SetDeny(downloads, false); }
        Assert.Equal("content", File.ReadAllText(held.QuarantinePath));
        Assert.Empty(Directory.GetFiles(downloads));
    }

    [Fact]
    public void A_quarantine_copy_that_does_not_match_its_hash_is_not_restored()
    {
        var downloads = Path.Combine(_dir, "Downloads");
        var held = Held("a.zip", "content", downloads);
        held.Sha256 = Sha("something else");
        Assert.Throws<InvalidDataException>(() => FileRestore.Restore(held));
        Assert.True(File.Exists(held.QuarantinePath));
        Assert.False(Directory.Exists(downloads) && Directory.EnumerateFileSystemEntries(downloads).Any());
    }

    [Fact]
    public void A_restore_to_another_drive_is_checked_and_leaves_no_temporary_file()
    {
        // The temp folder is on C:, the test output on the repository drive; skip when they are the same drive.
        var otherDrive = Path.Combine(AppContext.BaseDirectory, "restore-" + Guid.NewGuid().ToString("N"));
        if (string.Equals(Path.GetPathRoot(otherDrive), Path.GetPathRoot(_dir), StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var held = Held("big.bin", new string('x', 200_000), otherDrive);
            var restored = FileRestore.Restore(held);
            Assert.Equal(new string('x', 200_000), File.ReadAllText(restored));
            Assert.False(File.Exists(held.QuarantinePath));
            Assert.Single(Directory.GetFiles(otherDrive, "*", SearchOption.AllDirectories));
        }
        finally { try { Directory.Delete(otherDrive, true); } catch { } }
    }

    [Fact]
    public void Concurrent_changes_to_the_queue_lose_nothing()
    {
        Parallel.For(0, 50, i => QuarantineStore.Update(items => { items.Add(new QuarantineItem { Id = i.ToString(), FileName = $"f{i}" }); return true; }));
        Assert.Equal(50, QuarantineStore.Load().Count);
    }

    [Fact]
    public void A_failed_restore_stays_released_with_its_error_and_succeeds_on_retry()
    {
        var downloads = Path.Combine(_dir, "Downloads");
        Directory.CreateDirectory(downloads);
        var held = Held("a.zip", "content", downloads);
        List(held);
        SetDeny(downloads, true);
        try { FileRestore.RestoreApproved(_logs.Add); }
        finally { SetDeny(downloads, false); }
        var afterFailure = Stored(held.Id);
        Assert.Equal("APPROVED", afterFailure.Status);
        Assert.False(string.IsNullOrEmpty(afterFailure.RestoreError));
        Assert.True(File.Exists(held.QuarantinePath));

        FileRestore.RestoreApproved(_logs.Add);
        var afterRetry = Stored(held.Id);
        Assert.Equal("RESTORED", afterRetry.Status);
        Assert.Equal(Path.Combine(downloads, "a.zip"), afterRetry.RestoredPath);
        Assert.Null(afterRetry.RestoreError);
        Assert.Equal("content", File.ReadAllText(afterRetry.RestoredPath!));
    }

    [Fact]
    public void A_missing_copy_is_never_reported_as_restored()
    {
        var held = Held("a.zip", "content", Path.Combine(_dir, "Downloads"));
        File.Delete(held.QuarantinePath);
        List(held);
        FileRestore.RestoreApproved(_logs.Add);
        var stored = Stored(held.Id);
        Assert.Equal("APPROVED", stored.Status);
        Assert.Equal(FileRestore.MissingCopy, stored.RestoreError);
    }

    [Fact]
    public void Start_up_finishes_a_hold_interrupted_before_the_move()
    {
        var downloads = Path.Combine(_dir, "Downloads");
        Directory.CreateDirectory(downloads);
        var held = Held("a.exe", "download", downloads, status: "PENDING");
        File.Move(held.QuarantinePath, held.OriginalPath); // listed, but the move to quarantine never happened
        List(held);
        QuarantineStore.Reconcile();
        Assert.True(File.Exists(held.QuarantinePath));
        Assert.False(File.Exists(held.OriginalPath));
        Assert.Equal("PENDING", Stored(held.Id).Status);
    }

    [Fact]
    public void Start_up_recognises_a_restore_interrupted_before_its_status_was_saved()
    {
        var downloads = Path.Combine(_dir, "Downloads");
        Directory.CreateDirectory(downloads);
        var held = Held("a.zip", "content", downloads);
        File.Move(held.QuarantinePath, held.OriginalPath); // moved back, then the service stopped
        List(held);
        QuarantineStore.Reconcile();
        var stored = Stored(held.Id);
        Assert.Equal("RESTORED", stored.Status);
        Assert.Equal(held.OriginalPath, stored.RestoredPath);
    }

    [Fact]
    public void Start_up_never_takes_an_unrelated_file_with_the_same_name()
    {
        var downloads = Path.Combine(_dir, "Downloads");
        Directory.CreateDirectory(downloads);
        var held = Held("a.zip", "the held download", downloads, status: "PENDING");
        File.Delete(held.QuarantinePath);
        File.WriteAllText(held.OriginalPath, "a different file the user saved later");
        List(held);
        QuarantineStore.Reconcile();
        Assert.Equal("a different file the user saved later", File.ReadAllText(held.OriginalPath));
        Assert.Equal(FileRestore.MissingCopy, Stored(held.Id).RestoreError);
    }

    [Fact]
    public void Start_up_lists_a_quarantined_file_that_no_entry_points_to()
    {
        var id = Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(QuarantineStore.QuarantineDir, id + "_report.zip"), "orphan");
        var notes = QuarantineStore.Reconcile();
        var stored = Stored(id);
        Assert.Equal("PENDING", stored.Status);
        Assert.Equal("report.zip", stored.FileName);
        Assert.EndsWith(Path.Combine("Public", "Downloads", "report.zip"), stored.OriginalPath);
        Assert.Single(notes);
    }

    [Fact]
    public void An_unreadable_queue_is_set_aside_not_erased()
    {
        File.WriteAllText(QuarantineStore.PendingFile, "{ not json");
        Assert.Empty(QuarantineStore.Load());
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(QuarantineStore.PendingFile)!, "pending.json.broken-*"));
    }
}
