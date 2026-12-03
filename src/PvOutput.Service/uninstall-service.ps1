#Requires -RunAsAdministrator
param([string]$ServiceName = 'PVOutputService')
$ErrorActionPreference = 'Stop'
if (Get-Service $ServiceName -ErrorAction SilentlyContinue) {
    Stop-Service $ServiceName -ErrorAction SilentlyContinue
    sc.exe delete $ServiceName | Out-Null
    Write-Host "Removed service $ServiceName. Config and logs were left in place."
} else {
    Write-Host "Service $ServiceName is not installed."
}
