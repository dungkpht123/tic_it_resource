# Embedded in the Worker assembly. No command text comes from the server.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$WarningPreference = 'SilentlyContinue'
$ruleName = 'TIC-IT-Agent-Outgoing-v2'
$qosName = 'TIC-IT-Agent-Upload-v2'
$block = $env:TIC_NETWORK_BLOCK -eq '1'
$target = [uint64]$env:TIC_UPLOAD_BPS
$result = @{ blockOk=$false; qosOk=$false }

function Find-AgentRule([string]$store) {
    try {
        Get-NetFirewallRule -Name $ruleName -PolicyStore $store -ErrorAction Stop
    } catch {
        if ($_.CategoryInfo.Category -ne 'ObjectNotFound') { throw }
    }
}
function Remove-AgentRule {
    if (Find-AgentRule 'PersistentStore') {
        Remove-NetFirewallRule -PolicyStore PersistentStore -Name $ruleName -Confirm:$false
    }
}
function Get-AgentQos {
    Get-NetQosPolicy -PolicyStore ActiveStore | Where-Object { $_.Name -eq $qosName }
}

try {
    if (!$block) {
        Remove-AgentRule
        if (Find-AgentRule 'ActiveStore') { throw 'Rule still active' }
    } else {
        if (!$env:TIC_BLOCK_ADDRESSES) { throw 'Missing scope' }
        $marker = 'TIC Agent v2 / ' + $env:TIC_MANAGEMENT_IP
        $old = Find-AgentRule 'PersistentStore'
        if ($old -and $old.Description -ne $marker) { Remove-AgentRule; $old = $null }
        if (!$old) {
            $ranges = $env:TIC_BLOCK_ADDRESSES.Split(',')
            New-NetFirewallRule -PolicyStore PersistentStore -Name $ruleName -DisplayName $ruleName -Description $marker -Direction Outbound -Action Block -Profile Any -Enabled True -RemoteAddress $ranges | Out-Null
        }
        $rule = Find-AgentRule 'ActiveStore'
        if (!$rule -or $rule.Enabled -ne 'True' -or $rule.Action -ne 'Block' -or $rule.Direction -ne 'Outbound' -or $rule.Description -ne $marker) { throw 'Rule not active' }
        $profiles = Get-NetFirewallProfile -PolicyStore ActiveStore
        if (!$profiles -or ($profiles | Where-Object { $_.Enabled -ne 'True' })) { throw 'Firewall profile disabled' }
    }
    $result.blockOk = $true
} catch {
    if ($block) { try { Remove-AgentRule } catch {} }
}
try {
    $old = Get-AgentQos
    if ($target -eq 0) {
        if ($old) { Remove-NetQosPolicy -PolicyStore ActiveStore -Name $qosName -Confirm:$false }
    } elseif (!$old) {
        New-NetQosPolicy -Name $qosName -PolicyStore ActiveStore -Default -ThrottleRateActionBitsPerSecond $target | Out-Null
    } elseif ([uint64]$old.ThrottleRateAction -ne $target) {
        Set-NetQosPolicy -PolicyStore ActiveStore -Name $qosName -ThrottleRateActionBitsPerSecond $target -Confirm:$false | Out-Null
    }
    $check = Get-AgentQos
    $result.qosOk = if ($target -eq 0) { !$check } else { $null -ne $check -and [uint64]$check.ThrottleRateAction -eq $target }
} catch {
    $result.qosOk = $false
}
$result | ConvertTo-Json -Compress
