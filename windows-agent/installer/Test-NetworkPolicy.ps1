# Test the embedded script with in-memory policies only, without Windows admin privileges.
$ErrorActionPreference = 'Stop'
$policy = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\Agent.Worker\NetworkPolicy.ps1') -Raw
$policy = [scriptblock]::Create($policy)
$script:rules = @{}
$script:policies = @{'Other' = [pscustomobject]@{Name='Other'; ThrottleRateAction=500000}}
$script:firewallEnabled = 'True'
function Get-NetFirewallRule($Name,$PolicyStore) { $script:rules[$Name] }
function Get-NetFirewallProfile($PolicyStore) { [pscustomobject]@{ Enabled=$script:firewallEnabled } }
function New-NetFirewallRule($Name,$PolicyStore,$DisplayName,$Description,$RemoteAddress,$Profile,$Enabled,$Direction,$Action) {
    if (!$RemoteAddress -or $Name -ne 'TIC-IT-Agent-Outgoing-v2') { throw 'Invalid firewall scope' }
    $script:rules[$Name] = [pscustomobject]@{ Description=$Description; Enabled=$Enabled; Direction=$Direction; Action=$Action }
}
function Remove-NetFirewallRule($Name,$PolicyStore,$Confirm) { $script:rules.Remove($Name) }
function Get-NetQosPolicy($PolicyStore) { $script:policies.Values }
function New-NetQosPolicy($Name,$PolicyStore,[switch]$Default,$ThrottleRateActionBitsPerSecond) {
    if (!$Default -or $PolicyStore -ne 'ActiveStore') { throw 'Invalid QoS scope' }
    $script:policies[$Name] = [pscustomobject]@{ Name=$Name; ThrottleRateAction=$ThrottleRateActionBitsPerSecond }
}
function Set-NetQosPolicy($Name,$PolicyStore,$ThrottleRateActionBitsPerSecond,$Confirm) {
    $script:policies[$Name].ThrottleRateAction=$ThrottleRateActionBitsPerSecond
}
function Remove-NetQosPolicy($Name,$PolicyStore,$Confirm) { $script:policies.Remove($Name) }
function Test-DesiredState([int]$Mbps,[int]$Block,[bool]$ExpectBlockOk=$true) {
    $env:TIC_NETWORK_BLOCK="$Block"
    $env:TIC_MANAGEMENT_IP='192.168.1.20'
    $env:TIC_BLOCK_ADDRESSES='192.168.1.21-192.168.1.254'
    $env:TIC_UPLOAD_BPS=[string]($Mbps*1000000L)
    $report = & $policy | ConvertFrom-Json
    if (!$report.qosOk -or $report.blockOk -ne $ExpectBlockOk) { throw "Unexpected status $report" }
    $qos=$script:policies['TIC-IT-Agent-Upload-v2']
    if ($Mbps -eq 0 -and $qos) { throw 'Cap remained' }
    if ($Mbps -gt 0 -and $qos.ThrottleRateAction -ne $Mbps*1000000L) { throw 'Incorrect bit rate' }
    if ($script:rules.Count -ne [int]($Block -and $ExpectBlockOk)) { throw 'Incorrect firewall state' }
    if ($script:policies['Other'].ThrottleRateAction -ne 500000) { throw 'Unrelated rule changed' }
}
Test-DesiredState 0 0
Test-DesiredState 12 0
Test-DesiredState 7 1
Test-DesiredState 7 1
Test-DesiredState 10000 0
$script:firewallEnabled='False'
Test-DesiredState 7 1 $false
Test-DesiredState 0 0
Write-Output 'PASS simulated QoS, firewall, recovery, cleanup and unrelated policy preservation.'
