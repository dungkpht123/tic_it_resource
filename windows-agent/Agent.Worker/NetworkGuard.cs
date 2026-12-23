using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

public sealed class NetworkGuard(IConfiguration config, ILogger<NetworkGuard> log) : BackgroundService
{
    private sealed record Policy(string Version, bool NetworkBlocked, int UploadMbps, bool IsManagementServer);
    private sealed record Result(bool BlockOk, bool QosOk, string? BlockError = null, string? QosError = null);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string DeviceCode = Environment.MachineName.ToUpperInvariant();
    private static readonly string StatePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "TIC-IT-Resource-Agent", "network-block.json");

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var url = config["Agent:ApiBaseUrl"]?.TrimEnd('/');
        var key = config["Agent:EnrollmentKey"];
        if (!Uri.TryCreate(url, UriKind.Absolute, out var api) || string.IsNullOrWhiteSpace(key)) return;
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.Add("X-Agent-Key", key);
        string? confirmed = null;
        var checkAt = DateTime.MinValue;
        var lastContact = DateTime.UtcNow;
        bool mayHaveRules = true; // A previous service instance could have stopped unexpectedly.
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var response = await client.PostAsJsonAsync(url + "/agent/policy", new { deviceCode = DeviceCode, networkProtocol = 2 }, ct);
                    response.EnsureSuccessStatusCode();
                    var p = await response.Content.ReadFromJsonAsync<Policy>(Json, ct);
                    if (p is null || string.IsNullOrEmpty(p.Version) || p.UploadMbps is < 0 or > 10000)
                        throw new InvalidOperationException("Unsupported network policy");
                    lastContact = DateTime.UtcNow;
                    if (confirmed != p.Version || lastContact >= checkAt)
                    {
                        confirmed = null;
                        mayHaveRules = true;
                        Result r;
                        try { r = await Apply(p, api, ct); }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            log.LogWarning(ex, "Unable to verify network controls");
                            await Release();
                            r = new(false, false, "Agent không xác nhận được tường lửa.", "Agent không xác nhận được QoS.");
                        }
                        using var ack = await client.PostAsJsonAsync(url + "/agent/network-result", new {
                            deviceCode = DeviceCode, p.Version, r.BlockOk, r.QosOk, r.BlockError, r.QosError
                        }, ct);
                        ack.EnsureSuccessStatusCode();
                        var accepted = (await ack.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("accepted").GetBoolean();
                        if (!accepted)
                        {
                            confirmed = null;
                            if (p.NetworkBlocked) await Release();
                        }
                        else
                        {
                            confirmed = p.Version;
                            checkAt = DateTime.UtcNow.AddSeconds(r.BlockOk && r.QosOk ? 45 : 20);
                            mayHaveRules = p.NetworkBlocked || p.UploadMbps != 0 || !r.BlockOk || !r.QosOk;
                        }
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log.LogWarning(ex, "Network controls could not be confirmed");
                    // Fail open after loss of the management connection or an unacknowledged change.
                    if (mayHaveRules && (confirmed is null || (DateTime.UtcNow - lastContact).TotalSeconds >= 60 || DateTime.UtcNow >= checkAt))
                    {
                        confirmed = null;
                        mayHaveRules = !await Release();
                    }
                }
                await Task.Delay(TimeSpan.FromSeconds(8), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { if (mayHaveRules) await Release(); }
    }

    private async Task<bool> Release()
    {
        try
        {
            var result = await RunPolicy(null, 0, CancellationToken.None);
            if (result.BlockOk && result.QosOk) return true;
        }
        catch (Exception ex) { log.LogWarning(ex, "Could not release network policy"); }
        AgentLog.Write("Check TIC network policy cleanup on this PC.");
        return false;
    }

    private static async Task<Result> Apply(Policy p, Uri api, CancellationToken ct)
    {
        var validIPv4 = IPAddress.TryParse(api.Host, out var address) && address.AddressFamily == AddressFamily.InterNetwork;
        var local = api.IsLoopback || (address != null && NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(n => n.Address.Equals(address)));
        var protectedHost = local || p.IsManagementServer;
        var legacy = File.Exists(StatePath);
        var block = p.NetworkBlocked && !protectedHost && !legacy && validIPv4;
        var result = await RunPolicy(block ? address : null, protectedHost ? 0 : p.UploadMbps, ct);
        var error = legacy ? "Còn cấu hình chặn cũ. IT cần mở mạng bằng phiên bản cũ."
            : p.NetworkBlocked && protectedHost ? "Máy chủ IT được bảo vệ."
            : p.NetworkBlocked && !validIPv4 ? "Cần địa chỉ IPv4 cố định của máy chủ IT để chặn an toàn."
            : !result.BlockOk ? "Không xác nhận được quy tắc Windows Firewall. Kiểm tra dịch vụ và chính sách tường lửa." : null;
        var qosError = protectedHost && p.UploadMbps > 0 ? "Máy chủ IT được miễn giới hạn."
            : !result.QosOk ? "Windows chưa xác nhận QoS. Kiểm tra NetQos và các chính sách đang có." : null;
        return new(error == null, qosError == null, error, qosError);
    }

    // Restrict unicast traffic, leaving the management IPv4, loopback and DHCP broadcast reachable.
    internal static string BlockRanges(IPAddress server)
    {
        if (server.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(server))
            throw new ArgumentException("Management endpoint must be IPv4");
        var ip = BinaryPrimitives.ReadUInt32BigEndian(server.GetAddressBytes());
        if (ip < 0x01000000 || ip >= 0xe0000000) throw new ArgumentException("Invalid server IP");
        var result = new List<string> { "2000::/3", "fc00::/7" };
        static string Text(uint v) => $"{v >> 24}.{v >> 16 & 255}.{v >> 8 & 255}.{v & 255}";
        void Add(uint a, uint b)
        {
            if (a <= b) result.Add(a == b ? Text(a) : Text(a) + "-" + Text(b));
        }
        foreach (var (a,b) in new[] { (0x01000000u,0x7effffffu), (0x80000000u,0xdfffffffu) })
        {
            if (ip < a || ip > b) Add(a,b);
            else { Add(a,ip - 1); Add(ip + 1,b); }
        }
        return string.Join(",", result);
    }

    private static async Task<Result> RunPolicy(IPAddress? server, int mbps, CancellationToken ct)
    {
        using var source = typeof(NetworkGuard).Assembly.GetManifestResourceStream("NetworkPolicy.ps1")!;
        using var reader = new StreamReader(source);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", reader.ReadToEnd() }) start.ArgumentList.Add(arg);
        start.Environment["TIC_NETWORK_BLOCK"] = server == null ? "0" : "1";
        start.Environment["TIC_MANAGEMENT_IP"] = server?.ToString() ?? "";
        start.Environment["TIC_BLOCK_ADDRESSES"] = server == null ? "" : BlockRanges(server);
        start.Environment["TIC_UPLOAD_BPS"] = (mbps * 1_000_000L).ToString(CultureInfo.InvariantCulture);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("PowerShell unavailable");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var output = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        try { await child.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { if (!child.HasExited) child.Kill(entireProcessTree:true); throw; }
        await stderr;
        if (child.ExitCode != 0) return new(false, false);
        return JsonSerializer.Deserialize<Result>(await output, Json) ?? new(false, false);
    }
}
