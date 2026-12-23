#Requires -RunAsAdministrator
param(
    [string]$PublishDir = (Join-Path $PSScriptRoot "..\publish"),
    [string]$InstallDir = "$env:ProgramFiles\TIC IT Resource Agent"
)

$ErrorActionPreference = "Stop"
$serviceName = "TIC IT Resource Agent"
$exePath = Join-Path $InstallDir "Agent.Worker.exe"

if (-not (Test-Path (Join-Path $PublishDir "Agent.Worker.exe"))) {
    throw "Publish folder not found: $PublishDir"
}

if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $serviceName | Out-Null
    Start-Sleep -Seconds 2
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item -Path (Join-Path $PublishDir "*") -Destination $InstallDir -Recurse -Force

New-Service -Name $serviceName -BinaryPathName "`"$exePath`"" -DisplayName $serviceName -StartupType Automatic | Out-Null
Start-Service -Name $serviceName
Write-Host "Installed and started $serviceName"
Write-Host "InstallDir: $InstallDir"
