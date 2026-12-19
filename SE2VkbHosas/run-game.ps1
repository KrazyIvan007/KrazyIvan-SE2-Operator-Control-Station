param([switch]$NoLaunch)
& (Join-Path $PSScriptRoot "tools/launch.ps1") -NoLaunch:$NoLaunch
