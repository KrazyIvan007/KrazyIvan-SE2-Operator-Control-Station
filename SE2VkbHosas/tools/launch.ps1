# Open the SE2 Plugin Loader. Choose the game edition and enable SE2OCS in the loader.
param([switch]$NoLaunch)
$ErrorActionPreference = "Stop"
$loader = Join-Path ${env:ProgramFiles(x86)} "yellow51\SE2PL\SE2PluginLoader.exe"
if (!(Test-Path -LiteralPath $loader -PathType Leaf)) {
    throw "Open SE2 Plugin Loader from Start if installed elsewhere, or install it from https://se2pl.dev/download."
}
if ($NoLaunch) { Write-Output $loader; return }
Start-Process -FilePath $loader -WorkingDirectory (Split-Path -Parent $loader)
