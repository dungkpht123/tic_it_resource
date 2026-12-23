using System.Text;
using System.Text.Json;

public sealed class FileGateService : BackgroundService
{
    private readonly IConfiguration _cfg;
    private readonly ILogger<FileGateService> _log;
    private readonly HttpClient _http = new();
    private readonly string _deviceCode = Environment.MachineName.ToUpperInvariant();

    public FileGateService(IConfiguration cfg, ILogger<FileGateService> log)
    {
        _cfg = cfg;
        _log = log;
        _http.Timeout = TimeSpan.FromSeconds(15);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        QuarantineStore.EnsureReady();
        var baseUrl = (_cfg["Agent:ApiBaseUrl"] ?? "").TrimEnd('/');
        var key = _cfg["Agent:EnrollmentKey"] ?? "";
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(key)) return;
        _http.DefaultRequestHeaders.Add("X-Agent-Key", key);

        while (!stoppingToken.IsCancellationRequested)
        {
            try { await SyncAsync(baseUrl, stoppingToken); }
            catch (Exception ex) { _log.LogDebug(ex, "File gate sync failed"); }
            await Task.Delay(TimeSpan.FromSeconds(8), stoppingToken);
        }
    }

    // Files held while the server was unreachable have no request yet; send it now, so IT sees the file and the
    // device password can release it. A file held in the last minute is skipped: DownloadMonitor may still be sending it.
    private async Task SendMissingRequests(string baseUrl, CancellationToken ct)
    {
        var missing = QuarantineStore.Load().Where(x => x.Status == "PENDING" && string.IsNullOrWhiteSpace(x.RequestId)
            && (x.HeldAt == null || DateTime.Now - x.HeldAt > TimeSpan.FromMinutes(1))).ToList();
        foreach (var item in missing)
        {
            var payload = JsonSerializer.Serialize(new { deviceCode = _deviceCode, fileName = item.FileName, originalPath = item.OriginalPath, quarantinePath = item.QuarantinePath, sha256 = item.Sha256, fileSize = item.Size, reason = "File tải xuống lúc máy không kết nối được máy chủ. Cần mật khẩu IT." });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync(baseUrl + "/agent/file-requests", content, ct);
            if (!response.IsSuccessStatusCode) return;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var requestId = doc.RootElement.GetProperty("id").GetString() ?? "";
            QuarantineStore.Update(items => { var x = items.Find(i => i.Id == item.Id); if (x == null || x.RequestId != "") return false; x.RequestId = requestId; return true; });
            _log.LogInformation("Sent the request for {File}, held while offline", item.FileName);
        }
    }

    private async Task SyncAsync(string baseUrl, CancellationToken ct)
    {
        // Released files whose restore failed earlier (locked folder, no space...) are retried even without the server.
        FileRestore.RestoreApproved(AgentLog.Write);
        await SendMissingRequests(baseUrl, ct);
        // Nothing waiting for approval: skip the round-trip (the server returns up to 2000 rows each time).
        if (!QuarantineStore.Load().Any(x => x.Status == "PENDING" && !string.IsNullOrWhiteSpace(x.RequestId))) return;
        var payload = JsonSerializer.Serialize(new { deviceCode = _deviceCode });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(baseUrl + "/agent/file-requests/query", content, ct);
        if (!response.IsSuccessStatusCode) return;
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var remote = doc.RootElement.EnumerateArray().ToDictionary(
            x => x.GetProperty("id").GetString() ?? "",
            x => x.GetProperty("status").GetString() ?? "PENDING",
            StringComparer.OrdinalIgnoreCase);

        // IT's decision is recorded first (APPROVED); RestoreApproved then puts the file back and only a verified
        // restore becomes RESTORED, so a failed restore keeps the quarantine copy and is retried.
        QuarantineStore.Update(items =>
        {
            var changed = false;
            foreach (var item in items.Where(x => x.Status == "PENDING" && !string.IsNullOrWhiteSpace(x.RequestId)))
            {
                if (!remote.TryGetValue(item.RequestId, out var status)) continue;
                if (status == "APPROVED") { QuarantineStore.Allow(item.Sha256); item.Status = "APPROVED"; changed = true; }
                else if (status == "REJECTED") { item.Status = "REJECTED"; changed = true; }
            }
            return changed;
        });
        FileRestore.RestoreApproved(AgentLog.Write);
    }
}
