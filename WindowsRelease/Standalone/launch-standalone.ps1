# Starts the selected Steam edition of Space Engineers 2 with the bundled plugins.
# A plugin needs the game build it was made for or newer - an older game refuses it. package.ps1
# records that build in built-for.txt; if Steam's install is older, update the game in Steam.
param([switch]$NoLaunch, [switch]$MultiplayerPlaytest, [switch]$UsePluginSelections)
$ErrorActionPreference = "Stop"
# Judge by output, not $LASTEXITCODE: a script that succeeds without calling exit leaves it unset,
# and in a fresh PowerShell an unset (null) exit code is -ne 0.
$line = & (Join-Path $PSScriptRoot "find-game.ps1") -MultiplayerPlaytest:$MultiplayerPlaytest | Select-Object -First 1
if ($line -notmatch '^Steam\|') {
    Write-Output $line
    exit 1
}
$p = $line -split '\|'
$gameDir = $p[1]
$version = $null
[void][version]::TryParse($p[2], [ref]$version)
$pluginDirectory = $PSScriptRoot
$builtFor = Join-Path $pluginDirectory "built-for.txt"
$minVersion = [version]"0.0"
if ($MultiplayerPlaytest) {
    $pluginDirectory = Join-Path $PSScriptRoot "Playtest"
    $builtFor = Join-Path $pluginDirectory "built-for.txt"
    $playtestPlugin = Join-Path $pluginDirectory "SE2OCS.dll"
    if (!$version -or !(Test-Path -LiteralPath $playtestPlugin) -or !(Test-Path -LiteralPath $builtFor) -or
        ![version]::TryParse((Get-Content -LiteralPath $builtFor -Raw).Trim(), [ref]$minVersion) -or $version -ne $minVersion) {
        Write-Output "GAME NOT FOUND: SE2OCS does not have a compatible plugin for the installed Multiplayer Play Test build ($version)."
        exit 1
    }
    $plugins = @($playtestPlugin)
} else {
    $plugin = Join-Path $PSScriptRoot "SE2VkbHosas.dll"
    $telemetryPlugin = Join-Path $PSScriptRoot "SE2DamageMfd.dll"
    if (!(Test-Path -LiteralPath $plugin) -or !(Test-Path -LiteralPath $telemetryPlugin)) {
        throw "The bundled SE2VkbHosas.dll and SE2DamageMfd.dll plugins are required."
    }
    $plugins = @($plugin, $telemetryPlugin)
    if (Test-Path -LiteralPath $builtFor) {
        [void][version]::TryParse((Get-Content -LiteralPath $builtFor -Raw).Trim(), [ref]$minVersion)
    }
}

if ($UsePluginSelections) {
    $selected = ConvertFrom-Json -InputObject $env:SE2OCS_PLUGIN_SELECTIONS
    Remove-Item Env:SE2OCS_PLUGIN_SELECTIONS
    foreach ($path in @($selected)) {
        if ($path -isnot [string] -or $path -match '[;"\r\n]' -or
            $path -notmatch '(?i)\.dll$' -or ![IO.Path]::IsPathRooted($path)) {
            throw "A selected plugin path cannot be passed to Space Engineers 2. Remove it in Plugin Manager."
        }
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "An enabled plugin is missing: $path. Uncheck it or browse for the DLL in Plugin Manager."
        }
        if ($plugins -notcontains $path) { $plugins += $path }
    }
}
$pluginArgument = "-plugins:" + ($plugins -join ';')
if ($version -and $version -lt $minVersion) {
    throw "This plugin needs Space Engineers 2 $minVersion or newer; Steam has $version installed. Update the game in Steam and run again."
}

$gameExe = Join-Path $gameDir "SpaceEngineers2.exe"
$appId = if ($MultiplayerPlaytest) { "5568860" } else { "1133870" }
Write-Host "Game:   $gameExe ($version, Steam app $appId)"
Write-Host "Plugins: $pluginArgument"
Write-Host "Log:    $env:APPDATA\SpaceEngineers2\VkbHosas\"
if ($NoLaunch) { exit 0 }
if (Get-Process -Name SpaceEngineers2 -ErrorAction SilentlyContinue) { throw "Close Space Engineers 2 before launching it from SE2 Controls." }
$steamExe = (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -Name SteamExe -ErrorAction SilentlyContinue).SteamExe
if (!$steamExe -or !(Test-Path -LiteralPath $steamExe)) { throw "The Steam client executable could not be located." }
Start-Process -FilePath $steamExe -ArgumentList "-applaunch $appId `"$pluginArgument`""
