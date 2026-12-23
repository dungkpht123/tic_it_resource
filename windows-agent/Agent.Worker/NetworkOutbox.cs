using System.Text.Json;

// Network samples not sent yet (cable unplugged, hotspot, server down). Kept on disk, so shutting the PC down before
// the connection is back loses nothing. Samples that pile up merge into 5-minute buckets to keep the file small.
public sealed class NetworkOutbox {
 public sealed class Entry {
  public DateTime StartUtc { get; set; }
  public DateTime EndUtc { get; set; }
  public double Seconds { get; set; }
  public long Rx { get; set; }
  public long Tx { get; set; }
  public Dictionary<string, long[]> Apps { get; set; } = new(); // app name -> [rx, tx]
 }

 private static readonly TimeSpan Bucket = TimeSpan.FromMinutes(5);
 private static readonly TimeSpan Keep = TimeSpan.FromDays(14); // the dashboard shows 14 days
 private readonly string _file = Path.Combine(QuarantineStore.Root, "network-outbox.json");
 private List<Entry> _entries = new();
 private bool _fileHasData;
 private DateTime _savedUtc = DateTime.MinValue;

 public int Count => _entries.Count;

 public void Load() {
  try { if (File.Exists(_file)) _entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_file)) ?? new(); }
  catch { _entries = new(); }
  _fileHasData = _entries.Count > 0;
 }

 public void Add(DateTime nowUtc, double seconds, long rx, long tx, Dictionary<string, (long rx, long tx)> apps) {
  var last = _entries.LastOrDefault();
  if (last == null || nowUtc - last.StartUtc >= Bucket) {
   last = new Entry { StartUtc = nowUtc.AddSeconds(-seconds) };
   _entries.Add(last);
  }
  last.EndUtc = nowUtc;
  last.Seconds += seconds;
  last.Rx += rx;
  last.Tx += tx;
  foreach (var (name, v) in apps) {
   if (!last.Apps.TryGetValue(name, out var c)) last.Apps[name] = c = new long[2];
   c[0] += v.rx;
   c[1] += v.tx;
  }
  _entries.RemoveAll(e => nowUtc - e.EndUtc > Keep);
 }

 public List<Entry> Oldest(int max) => _entries.Take(max).ToList();

 public void RemoveOldest(int count) => _entries.RemoveRange(0, Math.Min(count, _entries.Count));

 // While everything gets sent the file is never touched; a backlog is written at most once a minute (and on stop).
 public void Save(bool force) {
  try {
   if (_entries.Count == 0) {
    if (_fileHasData) { File.WriteAllText(_file, "[]"); _fileHasData = false; }
    return;
   }
   if (!force && _fileHasData && DateTime.UtcNow - _savedUtc < TimeSpan.FromMinutes(1)) return;
   QuarantineStore.EnsureReady();
   File.WriteAllText(_file, JsonSerializer.Serialize(_entries));
   _fileHasData = true;
   _savedUtc = DateTime.UtcNow;
  }
  catch { }
 }
}
