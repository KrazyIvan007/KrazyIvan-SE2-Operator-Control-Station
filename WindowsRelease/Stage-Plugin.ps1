param(
    [Parameter(Mandatory)][string]$PayloadDirectory,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][version]$Version
)

$ErrorActionPreference = 'Stop'
$payload = (Resolve-Path -LiteralPath $PayloadDirectory).Path
$app = Get-Item -LiteralPath (Join-Path $payload 'KrazyIvan.SE2Controls.exe')
if ($app.VersionInfo.ProductVersion.Trim() -ne $Version.ToString()) {
    throw "Desktop payload does not match v$Version."
}
$plugins = Join-Path $payload 'SE2VkbHosas'
$names = @('SE2VkbHosas.dll', 'SE2DamageMfd.dll', '0Harmony.dll', '0Harmony-LICENSE.txt', 'built-for.txt')
$checks = foreach ($name in $names) {
    $file = Get-Item -LiteralPath (Join-Path $plugins $name)
    if ($file.PSIsContainer -or $file.Length -le 0) { throw "Invalid plugin package file: $name" }
    [pscustomobject]@{ File = $file; Hash = (Get-FileHash -LiteralPath $file.FullName).Hash }
}
$gameBuild = (Get-Content -LiteralPath (Join-Path $plugins 'built-for.txt') -Raw).Trim()
if ($gameBuild -notmatch '^\d+(\.\d+){1,3}$') { throw 'Unrecognized SE2 build number' }
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
foreach ($check in $checks) {
    $target = Join-Path $Destination $check.File.Name
    Copy-Item -LiteralPath $check.File.FullName -Destination $target -Force
    if ((Get-FileHash -LiteralPath $target).Hash -ne $check.Hash) {
        throw "Plugin copy failed verification: $($check.File.Name)"
    }
}
$metadata = [ordered]@{
    AppVersion = $Version.ToString()
    GameBuild = $gameBuild
    Files = @($checks | ForEach-Object { [ordered]@{ Name = $_.File.Name; SHA256 = $_.Hash } })
}
$metadata | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $Destination 'plugin-build.json') -Encoding utf8
