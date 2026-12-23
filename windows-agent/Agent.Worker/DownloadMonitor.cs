using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;

public sealed class DownloadMonitor : BackgroundService
{
    private readonly IConfiguration _cfg;
    private readonly ILogger<DownloadMonitor> _log;
    private readonly HttpClient _http = new();
    private readonly ConcurrentDictionary<string, byte> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _baseline = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly string _deviceCode = Environment.MachineName.ToUpperInvariant();
    // Extensions that pass without a password. IT manages the list on the dashboard; this built-in copy
    // is only used until the server list is fetched (or while the server is unreachable).
    private static readonly string[] DefaultAllowedExtensions = [".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".webp", ".bmp", ".dib", ".svg", ".ico", ".tif", ".tiff", ".heic", ".heif", ".avif", ".psd", ".docx"];
    private volatile HashSet<string> _allowedExt = new(DefaultAllowedExtensions, StringComparer.OrdinalIgnoreCase);

    public DownloadMonitor(IConfiguration cfg, ILogger<DownloadMonitor> log) { _cfg = cfg; _log = log; _http.Timeout = TimeSpan.FromSeconds(15); }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var baseUrl = (_cfg["Agent:ApiBaseUrl"] ?? "").TrimEnd('/');
        var key = _cfg["Agent:EnrollmentKey"] ?? "";
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(key)) { _log.LogWarning("Download blocker disabled: API URL/key missing"); return; }
        _http.DefaultRequestHeaders.Add("X-Agent-Key", key);

        try { DownloadPolicy.AllowBrowserDownloads(); UserPrompt.Show(); AgentLog.Write("Browser download block removed. Password prompt opened in the user session."); }
        catch (Exception ex) { AgentLog.Write("Cannot prepare download prompt: " + ex.Message); }
        QuarantineStore.EnsureReady();
        try { foreach (var note in QuarantineStore.Reconcile()) AgentLog.Write(note); }
        catch (Exception ex) { AgentLog.Write("Cannot check the quarantine folder: " + ex.Message); }
        await RefreshAllowedExtensions(baseUrl, stoppingToken);
        ReleaseAllowedFiles();

        foreach (var dir in ResolveWatchDirectories())
        {
            SnapshotExisting(dir);
            TryWatch(dir, baseUrl, stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try { DownloadPolicy.AllowBrowserDownloads(); } catch { }
            await RefreshAllowedExtensions(baseUrl, stoppingToken);
            foreach (var dir in ResolveWatchDirectories())
            {
                if (_watchers.All(w => !string.Equals(w.Path, dir, StringComparison.OrdinalIgnoreCase)))
                {
                    SnapshotExisting(dir);
                    TryWatch(dir, baseUrl, stoppingToken);
                }
                SweepDirectory(dir, baseUrl, stoppingToken);
            }
            // Watchers catch new files in real time; the full recursive sweep is only a safety net
            // for missed events. Running it every 2s re-scanned tens of thousands of files and lagged the PC.
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try { DownloadPolicy.AllowBrowserDownloads(); } catch { }
        await base.StopAsync(cancellationToken);
    }

    private void TryWatch(string dir, string baseUrl, CancellationToken stoppingToken)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            var source = SourceFromPath(dir);
            var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite, InternalBufferSize = 32768, EnableRaisingEvents = true };
            w.Created += (_, e) => _ = BlockPath(e.FullPath, source, baseUrl, stoppingToken);
            w.Renamed += (_, e) => _ = BlockPath(e.FullPath, source, baseUrl, stoppingToken);
            w.Changed += (_, e) => _ = BlockPath(e.FullPath, source, baseUrl, stoppingToken);
            _watchers.Add(w);
            _log.LogInformation("Blocking downloads in {Directory}", dir);
        }
        catch (Exception ex) { _log.LogWarning(ex, "Cannot watch directory {Directory}", dir); }
    }

    private void SnapshotExisting(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                _baseline.Add(file);
        }
        catch { }
    }

    private void SweepDirectory(string dir, string baseUrl, CancellationToken ct)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                _ = BlockPath(file, SourceFromPath(dir), baseUrl, ct);
        }
        catch { }
    }

    private async Task BlockPath(string path, string source, string baseUrl, CancellationToken ct)
    {
        try
        {
            // Cheap in-memory filters first: sweeps and watcher events hit this for every file.
            if (_baseline.Contains(path) || _seen.ContainsKey(path)) return;
            if (path.Contains(@"\systemprofile\", StringComparison.OrdinalIgnoreCase)) return;
            if (path.StartsWith(QuarantineStore.QuarantineDir, StringComparison.OrdinalIgnoreCase)) return;
            if (!ShouldGate(path)) return;
            if (Directory.Exists(path) || !File.Exists(path)) return;
            if (!_seen.TryAdd(path, 0)) return;

            if (!await WaitUntilStable(path, ct)) { _seen.TryRemove(path, out _); return; }
            var fi = new FileInfo(path);
            if (!fi.Exists) { _seen.TryRemove(path, out _); return; }
            string? hash = null;
            try
            {
                await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sha = SHA256.Create();
                hash = Convert.ToHexString(await sha.ComputeHashAsync(fs, ct)).ToLowerInvariant();
            }
            catch { }

            // Decide before reporting anything. Reporting first used to throw when the server was unreachable
            // (cable unplugged, phone hotspot), and the download then went through unheld.
            if (!QuarantineStore.IsAllowed(hash) && !await ServerAlreadyAllows(hash, baseUrl, ct))
            {
                await QuarantineAndRequest(fi, hash, source, baseUrl, ct);
                // The file has left this path, so forget it: otherwise downloading it again under the same name
                // (another browser or an incognito window) slipped through. The restored copy passes on its allowed hash.
                if (hash != null) _seen.TryRemove(path, out _);
            }
            await ReportEvent(fi, source, hash, baseUrl, ct);
        }
        catch (Exception ex)
        {
            _seen.TryRemove(path, out _);
            _log.LogDebug(ex, "Download hold failed for {Path}", path);
        }
    }

    private bool ShouldGate(string fullPath)
    {
        // Telegram's tdata holds its encrypted cache/session files (extensionless, thousands of them).
        // They are never user downloads; holding them breaks Telegram and causes endless re-download churn.
        if (fullPath.Contains(@"\Telegram Desktop\tdata\", StringComparison.OrdinalIgnoreCase)) return false;
        var fileName = Path.GetFileName(fullPath);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is ".crdownload" or ".tmp" or ".partial" or ".download") return false;
        if (_allowedExt.Contains(ext)) return false;
        return fileName.ToLowerInvariant() is not ("desktop.ini" or "thumbs.db");
    }

    private async Task RefreshAllowedExtensions(string baseUrl, CancellationToken ct)
    {
        try
        {
            var body = JsonSerializer.Serialize(new { deviceCode = _deviceCode });
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(baseUrl + "/agent/policy", content, ct);
            if (!response.IsSuccessStatusCode) return;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("allowedExtensions", out var list) || list.ValueKind != JsonValueKind.Array) return;
            var next = new HashSet<string>(list.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.StartsWith('.')), StringComparer.OrdinalIgnoreCase);
            if (next.SetEquals(_allowedExt)) return;
            _allowedExt = next;
            AgentLog.Write("Allowed extensions updated: " + string.Join(", ", next.Order()));
            ReleaseAllowedFiles();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { _log.LogDebug(ex, "Cannot refresh allowed extensions"); }
    }

    // Give back held files whose extension is allowed now (e.g. after IT adds .docx on the dashboard).
    private void ReleaseAllowedFiles()
    {
        try
        {
            var allowed = _allowedExt;
            QuarantineStore.Update(items =>
            {
                var released = items.Where(x => x.Status == "PENDING" && allowed.Contains(Path.GetExtension(x.FileName))).ToList();
                foreach (var item in released) { item.Status = "APPROVED"; AgentLog.Write("Released allowed download " + item.FileName); }
                return released.Count > 0;
            });
            // Same restore as a password or IT release: an existing file is never replaced.
            FileRestore.RestoreApproved(AgentLog.Write);
        }
        catch (Exception ex) { AgentLog.Write("Cannot release allowed downloads: " + ex.Message); }
    }

    private static async Task<bool> WaitUntilStable(string path, CancellationToken ct)
    {
        long previous = -1;
        var stable = 0;
        for (var i = 0; i < 20 && !ct.IsCancellationRequested; i++)
        {
            if (!File.Exists(path)) return false;
            var length = new FileInfo(path).Length;
            if (length == previous) stable++; else stable = 0;
            previous = length;
            if (stable >= 2) return true;
            await Task.Delay(500, ct);
        }
        return File.Exists(path);
    }

    // An unreachable server answers "not allowed" within a few seconds, so the file is held instead of waiting or passing.
    private async Task<bool> ServerAlreadyAllows(string? hash, string baseUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(hash)) return false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            var body = JsonSerializer.Serialize(new { deviceCode = _deviceCode, sha256 = hash });
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(baseUrl + "/agent/file-requests/check", content, cts.Token);
            if (!response.IsSuccessStatusCode) return false;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
            var allowed = doc.RootElement.TryGetProperty("allowed", out var flag) && flag.GetBoolean();
            if (allowed) QuarantineStore.Allow(hash);
            return allowed;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
    }

    // A record for the server only: best effort, after the hold decision, and never undoes it.
    private async Task ReportEvent(FileInfo fi, string source, string? hash, string baseUrl, CancellationToken ct)
    {
        try
        {
            var ev = new { fileName = fi.Name, filePath = fi.FullName, sourceApp = source, sourceConfidence = source == "Unknown" ? "low" : "medium", fileExtension = fi.Extension, fileSize = fi.Length, sha256 = hash, detectionMethod = "download_held", detectedAt = DateTimeOffset.UtcNow };
            var payload = JsonSerializer.Serialize(new { deviceCode = _deviceCode, events = new[] { ev } });
            using var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await _http.PostAsync(baseUrl + "/agent/download-events/batch", content, cts.Token);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { }
    }

    private async Task QuarantineAndRequest(FileInfo fi, string? hash, string source, string baseUrl, CancellationToken ct)
    {
        QuarantineStore.EnsureReady();
        if (!fi.Exists) return;
        var id = Guid.NewGuid().ToString("N");
        var quarantinePath = Path.Combine(QuarantineStore.QuarantineDir, id + "_" + fi.Name);
        var item = new QuarantineItem { Id = id, FileName = fi.Name, OriginalPath = fi.FullName, QuarantinePath = quarantinePath, Sha256 = hash, Status = "PENDING", Size = fi.Length, HeldAt = DateTime.Now };
        // Listed before the move: a crash in between leaves an entry that Reconcile completes, never an unlisted file.
        QuarantineStore.Update(items => { items.Add(item); return true; });
        try { File.Move(fi.FullName, quarantinePath); }
        catch
        {
            QuarantineStore.Update(items => items.RemoveAll(x => x.Id == id) > 0);
            throw;
        }
        // Show the popup right away; it picks up the RequestId when the server call below saves it.
        try { UserPrompt.Show(); } catch (Exception ex) { AgentLog.Write("Cannot show password prompt: " + ex.Message); }

        try
        {
            var req = JsonSerializer.Serialize(new { deviceCode = _deviceCode, fileName = fi.Name, originalPath = fi.FullName, quarantinePath, sha256 = hash, fileSize = fi.Length, sourceApp = source, reason = "File vừa tải xuống. Cần mật khẩu IT hoặc phê duyệt trên Dashboard." });
            using var reqContent = new StringContent(req, System.Text.Encoding.UTF8, "application/json");
            using var reqResponse = await _http.PostAsync(baseUrl + "/agent/file-requests", reqContent, ct);
            if (reqResponse.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await reqResponse.Content.ReadAsStringAsync(ct));
                var requestId = doc.RootElement.GetProperty("id").GetString() ?? "";
                QuarantineStore.Update(items => { var x = items.Find(i => i.Id == id); if (x == null) return false; x.RequestId = requestId; return true; });
            }
            AgentLog.Write("Held download and requested approval: " + fi.Name);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The file stays held; FileGateService sends the request once the server answers again.
            AgentLog.Write("Held download " + fi.Name + "; request not sent yet: " + ex.Message);
        }
    }

    private IEnumerable<string> ResolveWatchDirectories()
    {
        var configured = _cfg.GetSection("DownloadMonitoring:Directories").Get<string[]>() ?? Array.Empty<string>();
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in configured.Select(Environment.ExpandEnvironmentVariables))
        {
            if (string.IsNullOrWhiteSpace(dir) || dir.Contains("systemprofile", StringComparison.OrdinalIgnoreCase)) continue;
            resolved.Add(dir);
        }

        foreach (var userDir in ResolveUserProfiles())
        {
            resolved.Add(ResolveDownloadsFolder(userDir));
            resolved.Add(Path.Combine(userDir, "Downloads"));
            resolved.Add(Path.Combine(userDir, "OneDrive", "Downloads"));
            resolved.Add(Path.Combine(userDir, "AppData", "Roaming", "Telegram Desktop"));
            resolved.Add(Path.Combine(userDir, "AppData", "Local", "ZaloPC"));
        }
        return resolved.Where(dir => !string.IsNullOrWhiteSpace(dir));
    }

    private static IEnumerable<string> ResolveUserProfiles()
    {
        var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usersRoot = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "..", "Users"));
        if (Directory.Exists(usersRoot))
        {
            foreach (var userDir in Directory.GetDirectories(usersRoot))
            {
                var name = Path.GetFileName(userDir);
                if (name is "Public" or "Default" or "Default User" or "All Users") continue;
                profiles.Add(userDir);
            }
        }
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
            if (key != null)
            {
                foreach (var sid in key.GetSubKeyNames())
                {
                    using var profile = key.OpenSubKey(sid);
                    var path = profile?.GetValue("ProfileImagePath") as string;
                    if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path) && !path.EndsWith(@"\systemprofile", StringComparison.OrdinalIgnoreCase))
                        profiles.Add(path);
                }
            }
        }
        catch { }
        return profiles;
    }

    private static string ResolveDownloadsFolder(string userDir)
    {
        try
        {
            using var profileList = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
            if (profileList != null)
            {
                foreach (var id in profileList.GetSubKeyNames())
                {
                    using var profile = profileList.OpenSubKey(id);
                    var path = profile?.GetValue("ProfileImagePath") as string;
                    if (!string.Equals(path, userDir, StringComparison.OrdinalIgnoreCase)) continue;
                    using var shells = Microsoft.Win32.Registry.Users.OpenSubKey(id + @"\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
                    var downloads = shells?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") as string;
                    if (!string.IsNullOrWhiteSpace(downloads))
                        return Environment.ExpandEnvironmentVariables(downloads.Replace("%USERPROFILE%", userDir));
                }
            }
        }
        catch { }
        return Path.Combine(userDir, "Downloads");
    }

    private static string SourceFromPath(string path)
    {
        var p = path.ToLowerInvariant();
        if (p.Contains("telegram")) return "Telegram";
        if (p.Contains("zalo")) return "Zalo";
        if (p.Contains("\\downloads") || p.EndsWith("/downloads")) return "Unknown";
        if (p.Contains("chrome")) return "Chrome";
        if (p.Contains("edge")) return "Microsoft Edge";
        return "Unknown";
    }

    public override void Dispose() { foreach (var w in _watchers) w.Dispose(); _http.Dispose(); base.Dispose(); }
}
