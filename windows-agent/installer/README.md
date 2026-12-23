# Windows Agent packaging

The current package is `TIC_IT_Resource_Agent_Setup_v2.0.1.msi`. Keep the MSI internal because it includes the agent configuration.

## Build

Run these commands at the repository root. Publish both applications together so the installer includes the desktop prompt. Use an absolute bind path so WiX can find the runtime files. Start from an empty publish folder. Both apps share it and the Prompt publish (.NET 8) overwrites shared DLLs, so a Worker package that needs System.Text.Json 9 or later fails at service start; 1.2.18 did. Check new package versions before upgrading them.

```powershell
dotnet test windows-agent/Agent.Worker.Tests/Agent.Worker.Tests.csproj   # restore and quarantine regression tests, real temp files
$publish = 'windows-agent/Agent.Worker/bin/LanPackage'
if (Test-Path $publish) { Remove-Item -LiteralPath $publish -Recurse -Force }
dotnet publish windows-agent/Agent.Worker/Agent.Worker.csproj -c Release -r win-x64 --self-contained true -o $publish
dotnet publish windows-agent/Agent.Prompt/Agent.Prompt.csproj -c Release -r win-x64 --self-contained true -o $publish
Copy-Item -LiteralPath windows-agent/Agent.Worker/appsettings.json -Destination $publish -Force
$packageDir = (Resolve-Path -LiteralPath $publish).Path
wix build windows-agent/installer/Package.wxs -arch x64 -bindpath "Publish=$packageDir" -pdbtype none -wx -o TIC_IT_Resource_Agent_Setup_v2.0.1.msi
```

## Network controls in 1.2.18

Use **Mạng → Cài đặt chung** for the Windows outbound QoS rate and two warning thresholds. **Cài đặt** on each row accepts an optional employee label and a choice of inherited rate, custom rate or exemption. Rates are in decimal Mbps. The initial rate is unlimited. The initial 60-second thresholds are 50 Mbps down and 20 Mbps up. A threshold of zero disables that warning. Warnings do not trigger blocks.

Before upgrading a device, unblock it with the previous agent and verify its normal connectivity. Version 1.2.18 leaves legacy routing and firewall defaults untouched. A remaining legacy network-block.json file triggers a recovery warning. Test the installer on an IT-controlled Windows machine before rollout. Have local access available and check its connection to the management IPv4 address, policy acknowledgement, upload throughput and removal of the cap. Existing QoS rules can take precedence. Total adapter traffic includes LAN transfers and multiple connections can affect throughput. Download speeds are monitored only.

The worker verifies its own Windows QoS policy in ActiveStore and checks its outbound firewall rule in ActiveStore. The firewall rule is local and persistent, so it can survive an abrupt service crash. On normal service stop or loss of policy confirmation the worker attempts to release only its own controls. In the event of a crash, request **Mở mạng** and start the service. If that fails, local IT can stop the service and remove only the rule named `TIC-IT-Agent-Outgoing-v2` in Windows Firewall and the QoS policy named `TIC-IT-Agent-Upload-v2` in ActiveStore. Check connectivity before restarting. Do not reset the system firewall or change default routes.

## LAN reporting

The agent sends the computer name and IPv4 addresses with their CIDR subnets at registration. It refreshes the addresses every heartbeat (about 15 seconds), prioritizing connected Ethernet and Wi-Fi adapters with a gateway. It skips common virtual adapters. No subnet configuration is required. The dashboard shows the last known network for an offline device.

Earlier agents can still report LAN data. Upgrade them to stop the external public IP lookup and the transmission of the Windows account, OS and MAC address during registration. Existing data is retained. The local subnet alone cannot establish whether a device is on company premises.

## Fallback install without MSI

Copy the built `LanPackage` folder to `windows-agent/publish` on the employee PC and run PowerShell as Administrator:

```powershell
powershell -ExecutionPolicy Bypass -File windows-agent/installer/Install-Agent.ps1
```

Configure `Agent:ApiBaseUrl` to the management PC LAN address, not `localhost`. Do not embed a reusable production enrollment secret in a publicly downloadable installer.
