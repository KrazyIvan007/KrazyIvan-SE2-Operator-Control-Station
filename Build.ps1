param(
    [string]$Game2Dir,
    [ValidateSet("Debug", "Release")][string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
if (!$Game2Dir) {
    $steam = & (Join-Path $PSScriptRoot 'SE2VkbHosas/tools/find-game.ps1') | Select-Object -First 1
    if ($steam -notmatch '^Steam\|') { throw "SE2 Steam discovery failed. $steam" }
    $Game2Dir = ($steam -split '\|')[1]
}
$Game2Dir = (Resolve-Path -LiteralPath $Game2Dir).Path
if (!(Test-Path -LiteralPath (Join-Path $Game2Dir 'Game2.Simulation.dll'))) {
    throw 'Game2Dir must point to the installed SE2 Game2 folder.'
}
foreach ($project in 'SE2VkbHosas','SE2DamageMfd','SE2OCS','VkbHosasControl') {
    dotnet build (Join-Path $PSScriptRoot $project) -c $Configuration "-p:Game2Dir=$Game2Dir" --nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $project." }
}
