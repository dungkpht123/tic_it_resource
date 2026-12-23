using System.Text.Json;

namespace Agent.Prompt;

public sealed class QuarantineItem
{
    public string Id { get; set; } = "";
    public string RequestId { get; set; } = "";
    public string FileName { get; set; } = "";
    public string OriginalPath { get; set; } = "";
    public string QuarantinePath { get; set; } = "";
    public string? Sha256 { get; set; }
    public string Status { get; set; } = "PENDING";
    public long Size { get; set; }
    public DateTime? HeldAt { get; set; }
}

public static class PendingStore
{
    internal static readonly string PendingFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "TIC-IT-Resource-Agent",
        "pending.json");

    public static List<QuarantineItem> Load()
    {
        try
        {
            if (!File.Exists(PendingFile)) return new();
            // Delete sharing lets the agent swap in a new list while this read is open.
            using var fs = new FileStream(PendingFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<List<QuarantineItem>>(fs) ?? new();
        }
        catch { return new(); }
    }
}
