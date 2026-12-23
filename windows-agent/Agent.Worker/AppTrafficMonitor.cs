using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Network bytes per application, from the kernel TCP/IP ETW events (the same source Windows Resource Monitor uses).
// Totals are keyed by process image name (chrome.exe, Zalo.exe...) and drained by Worker with every network sample.
public sealed class AppTrafficMonitor : BackgroundService {
 private const string SessionName = "TIC-IT-Agent-AppTraffic";
 private readonly ILogger<AppTrafficMonitor> _log;
 private readonly object _lock = new();
 private Dictionary<string, (long rx, long tx)> _bytes = new(StringComparer.OrdinalIgnoreCase);
 private readonly ConcurrentDictionary<int, string> _names = new();

 public AppTrafficMonitor(ILogger<AppTrafficMonitor> log) { _log = log; }

 // ProcessTrace blocks its thread until the session is disposed, so it gets a dedicated one.
 protected override Task ExecuteAsync(CancellationToken ct) =>
  Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

 private void Run(CancellationToken ct) {
  try {
   // Same name every start: Create mode stops a session left behind by a crashed agent.
   using var session = new TraceEventSession(SessionName) { BufferSizeMB = 4, StopOnDispose = true };
   using var stop = ct.Register(() => session.Dispose());
   session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP | KernelTraceEventParser.Keywords.Process);
   var k = session.Source.Kernel;
   k.ProcessDCStart += p => _names[p.ProcessID] = p.ImageFileName;
   k.ProcessStart += p => _names[p.ProcessID] = p.ImageFileName;
   k.ProcessStop += p => _names.TryRemove(p.ProcessID, out _);
   k.TcpIpRecv += e => Add(e.ProcessID, e.size, true, e.saddr, e.daddr);
   k.TcpIpSend += e => Add(e.ProcessID, e.size, false, e.saddr, e.daddr);
   k.TcpIpRecvIPV6 += e => Add(e.ProcessID, e.size, true, e.saddr, e.daddr);
   k.TcpIpSendIPV6 += e => Add(e.ProcessID, e.size, false, e.saddr, e.daddr);
   k.UdpIpRecv += e => Add(e.ProcessID, e.size, true, e.saddr, e.daddr);
   k.UdpIpSend += e => Add(e.ProcessID, e.size, false, e.saddr, e.daddr);
   k.UdpIpRecvIPV6 += e => Add(e.ProcessID, e.size, true, e.saddr, e.daddr);
   k.UdpIpSendIPV6 += e => Add(e.ProcessID, e.size, false, e.saddr, e.daddr);
   _log.LogInformation("Per-application network monitor started");
   session.Source.Process();
  } catch (Exception ex) when (!ct.IsCancellationRequested) {
   // Not fatal: the device totals still work, only the per-app breakdown is missing.
   _log.LogWarning(ex, "Per-application network monitor unavailable");
  }
 }

 private void Add(int pid, int size, bool received, IPAddress? src, IPAddress? dst) {
  if (size <= 0 || src == null || dst == null) return;
  // Loopback / same-host traffic never leaves the PC (local proxies, dev servers).
  if (IPAddress.IsLoopback(src) || IPAddress.IsLoopback(dst) || src.Equals(dst)) return;
  var name = _names.GetOrAdd(pid, LookupName);
  lock (_lock) {
   _bytes.TryGetValue(name, out var c);
   _bytes[name] = received ? (c.rx + size, c.tx) : (c.rx, c.tx + size);
  }
 }

 private static string LookupName(int pid) {
  if (pid is 0 or 4) return "System";
  try { using var p = Process.GetProcessById(pid); return p.ProcessName + ".exe"; } catch { return $"PID {pid}"; }
 }

 // Takes the totals collected since the previous call.
 public Dictionary<string, (long rx, long tx)> Drain() {
  lock (_lock) { var d = _bytes; _bytes = new(StringComparer.OrdinalIgnoreCase); return d; }
 }

 public static object[] Top(Dictionary<string, (long rx, long tx)> apps, int count) =>
  apps.Where(a => a.Value.rx + a.Value.tx > 0)
   .OrderByDescending(a => a.Value.rx + a.Value.tx)
   .Take(count)
   .Select(a => (object)new { name = a.Key, rx = a.Value.rx, tx = a.Value.tx })
   .ToArray();
}
