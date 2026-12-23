using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;

public class Worker : BackgroundService {
 private readonly ILogger<Worker> _log; private readonly IConfiguration _config; private readonly HttpClient _http = new();
 private string DeviceCode => Environment.MachineName.ToUpperInvariant();
 private bool _registered;
 private readonly AppTrafficMonitor _apps;
 public Worker(ILogger<Worker> log,IConfiguration config,AppTrafficMonitor apps){_log=log;_config=config;_apps=apps;_http.Timeout=TimeSpan.FromSeconds(15);}
 protected override async Task ExecuteAsync(CancellationToken stoppingToken){
  var baseUrl=_config["Agent:ApiBaseUrl"]?.TrimEnd('/') ?? throw new Exception("Agent:ApiBaseUrl missing");
  var key=_config["Agent:EnrollmentKey"] ?? throw new Exception("Agent:EnrollmentKey missing");
  _http.DefaultRequestHeaders.Add("X-Agent-Key",key);
  _outbox.Load(); // samples a previous run could not send before the PC was shut down
  Dictionary<string,(long rx,long tx)>? lastCounters=null;
  var lastRead=DateTime.UtcNow;
  try{
   while(!stoppingToken.IsCancellationRequested){
    // Measure every round whether or not the server answers: use while unplugged or on a hotspot is sent later.
    var counters=ReadNetworkCounters();
    var now=DateTime.UtcNow;
    var apps=_apps.Drain();
    // Traffic before the first counter baseline has no matching interval.
    if(lastCounters!=null){ var (rx,tx)=NetworkDelta(lastCounters,counters); _outbox.Add(now,(now-lastRead).TotalSeconds,rx,tx,apps); }
    lastCounters=counters;
    lastRead=now;
    try{
     var lan=GetLanNetworks();
     if(!_registered){ await Register(baseUrl,lan,stoppingToken); _registered=true; }
     await SendHeartbeat(baseUrl,lan,stoppingToken);
     await SendOutbox(baseUrl,stoppingToken);
    }catch(Exception ex) when(!stoppingToken.IsCancellationRequested){_registered=false;_log.LogWarning(ex,"Agent could not contact management server; will retry");}
    _outbox.Save(false);
    await Task.Delay(TimeSpan.FromSeconds(15),stoppingToken);
   }
  }
  finally{ _outbox.Save(true); }
 }
 private readonly NetworkOutbox _outbox=new();
 // Oldest first, 100 per request: a backlog from days offline goes out within a few rounds.
 private async Task SendOutbox(string url,CancellationToken ct){
  for(var round=0;round<20 && _outbox.Count>0;round++){
   var batch=_outbox.Oldest(100);
   var now=DateTime.UtcNow;
   var samples=batch.Select(e=>new{ageSeconds=Math.Max(0,(now-e.EndUtc).TotalSeconds),seconds=e.Seconds,receivedBytes=e.Rx,sentBytes=e.Tx,
    apps=AppTrafficMonitor.Top(e.Apps.ToDictionary(a=>a.Key,a=>(a.Value[0],a.Value[1])),40)});
   await Post(url+"/agent/network/batch",new{deviceCode=DeviceCode,samples},ct);
   _outbox.RemoveOldest(batch.Count);
  }
 }
 private sealed record LanNetwork(string ip, string subnet);
 private async Task Register(string url,LanNetwork[] lan,CancellationToken ct){
  var payload=new{deviceCode=DeviceCode,hostname=Environment.MachineName,ipAddress=lan.FirstOrDefault()?.ip,lanNetworks=lan};
  await Post(url+"/agent/register",payload,ct);
  _log.LogInformation("Registered device {DeviceCode}",DeviceCode);
 }
 private Task SendHeartbeat(string url,LanNetwork[] lan,CancellationToken ct)=>
  Post(url+"/agent/heartbeat",new{deviceCode=DeviceCode,ipAddress=lan.FirstOrDefault()?.ip,lanNetworks=lan},ct);

 // Re-read all connected Ethernet and Wi-Fi adapters after a DHCP change or network switch.
 private static LanNetwork[] GetLanNetworks()=>NetworkInterface.GetAllNetworkInterfaces()
  .Where(n=>n.OperationalStatus==OperationalStatus.Up && !IsVirtualAdapter(n)
   && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
      or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT)
  .Select(n=>n.GetIPProperties())
  .OrderByDescending(p=>p.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
  .SelectMany(p=>p.UnicastAddresses)
  .Where(a=>a.Address.AddressFamily==AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address)
   && !a.Address.Equals(IPAddress.Any) && !a.Address.ToString().StartsWith("169.254."))
  .Select(a=>new LanNetwork(a.Address.ToString(),Subnet(a.Address,a.PrefixLength)))
  .DistinctBy(n=>n.ip)
  .ToArray();
 private static string Subnet(IPAddress ip,int prefix){var b=ip.GetAddressBytes();var mask=prefix<=0?0u:uint.MaxValue<<(32-Math.Min(prefix,32));var v=((uint)b[0]<<24|(uint)b[1]<<16|(uint)b[2]<<8|b[3])&mask;return $"{v>>24}.{(v>>16)&255}.{(v>>8)&255}.{v&255}/{prefix}";}
 private async Task Post(string url,object payload,CancellationToken ct){var json=JsonSerializer.Serialize(payload);using var content=new StringContent(json,Encoding.UTF8,"application/json");using var response=await _http.PostAsync(url,content,ct);response.EnsureSuccessStatusCode();}
 // Traffic is measured on physical adapters only. VPN and virtual adapters (OpenVPN, Hyper-V/WSL, VMware...) carry
 // traffic that also crosses the physical adapter, so adding them counted the same bytes twice.
 private static readonly string[] VirtualAdapterKeywords={"virtual","hyper-v","vethernet","tap-windows","vpn","wireguard","wintun","tunnel","vmware","virtualbox","npcap","loopback"};
 private static bool IsVirtualAdapter(NetworkInterface n){var text=(n.Description+" "+n.Name).ToLowerInvariant();return VirtualAdapterKeywords.Any(text.Contains);}
 private static Dictionary<string,(long rx,long tx)> ReadNetworkCounters(){
  var map=new Dictionary<string,(long rx,long tx)>();
  foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
   if(n.OperationalStatus!=OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel || IsVirtualAdapter(n)) continue;
   try{var s=n.GetIPv4Statistics();map[n.Id]=(s.BytesReceived,s.BytesSent);}catch(NetworkInformationException){}
  }
  return map;
 }
 // Per-adapter delta. An adapter missing from the previous read (cable plugged in, Wi-Fi switched on) only sets its
 // baseline, so its lifetime counter no longer shows up as one huge spike; a counter that went backwards counts 0.
 private static (long rx,long tx) NetworkDelta(Dictionary<string,(long rx,long tx)> last,Dictionary<string,(long rx,long tx)> now){
  long rx=0,tx=0;
  foreach(var (id,c) in now) if(last.TryGetValue(id,out var p)){rx+=Math.Max(0,c.rx-p.rx);tx+=Math.Max(0,c.tx-p.tx);}
  return (rx,tx);
 }

}
