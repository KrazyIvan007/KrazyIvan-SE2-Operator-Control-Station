#requires -Version 7.2
# Local release check only. Run after restoring all four plugin projects.
[CmdletBinding()]
param(
    [string]$StandardGame = "${env:ProgramFiles(x86)}\Steam\steamapps\common\SpaceEngineers2\Game2",
    [string]$PlaytestGame = "${env:ProgramFiles(x86)}\Steam\steamapps\common\SpaceEngineers2Playtest\Game2",
    [string]$StandalonePayload,
    [string]$SE2PLDirectory,
    [switch]$SourceOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$sdk = Join-Path $root 'dotnet-sdk\dotnet.exe'
if (!(Test-Path -LiteralPath $sdk)) { $sdk = 'dotnet' }
if ($SourceOnly -and ($StandalonePayload -or $SE2PLDirectory)) { throw 'SourceOnly cannot verify a staged release.' }
if (!$SourceOnly -and (!$StandalonePayload -or !$SE2PLDirectory)) {
    throw 'Supply both -StandalonePayload and -SE2PLDirectory for deployment, or use -SourceOnly for an early build check.'
}

function Test-PluginDependencies($Project, $Game, $StageFolders) {
    $gameDir = (Get-Item -LiteralPath $Game).FullName
    $version = (Get-Item -LiteralPath "$gameDir\Game2.Simulation.dll").VersionInfo.FileVersion
    $tfm = (Get-Content -Raw -LiteralPath "$gameDir\SpaceEngineers2.runtimeconfig.json" | ConvertFrom-Json).runtimeOptions.tfm
    $deps = Get-Content -Raw -LiteralPath "$gameDir\SpaceEngineers2.deps.json" | ConvertFrom-Json -AsHashtable
    $target = $deps.targets[$deps.runtimeTarget.name]
    if (!$target -or !$version -or !$tfm) { throw "Incomplete SE2 metadata in $gameDir" }

    $out = Join-Path $root "obj\dependency-check\$Project"
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $diagnostics = Join-Path $out 'build.log'
    $raw = & $sdk msbuild "$root\$Project\$Project.csproj" -nologo -t:Rebuild -v:quiet -p:Configuration=Release -p:UseSharedCompilation=false "-p:Game2Dir=$gameDir" "-p:IntermediateOutputPath=$out/obj/" "-p:OutDir=$out/bin/" "-warnAsError:MSB3277,MSB3245,MSB3243,MSB3258" -getProperty:TargetFramework,TargetPath -getItem:ReferencePath,GameRef,GameAssembly 2> $diagnostics
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $diagnostics | Select-String 'error' | Select-Object -First 6 | Write-Host
        throw "Release build failed. See $diagnostics"
    }
    $build = $raw | Out-String | ConvertFrom-Json
    if ($build.Properties.TargetFramework -ne $tfm) { throw "SE2 $version uses $tfm, plugin targets $($build.Properties.TargetFramework)." }
    $refs = @{}
    foreach ($ref in $build.Items.ReferencePath) { $refs[$ref.Filename] = $ref.FullPath }
    $hostRefs = @($build.Items.GameRef) + @($build.Items.GameAssembly)
    if ('Game2.Simulation' -notin $hostRefs.Identity) { throw "No game references found for $Project." }
    foreach ($name in $hostRefs.Identity) {
        if ($refs[$name] -ne (Join-Path $gameDir "$name.dll")) { throw "Wrong game reference for $name in $Project." }
    }

    # A package name alone in deps.json does not override the shared framework.
    # Require a runtime asset before selecting a private copy supplied by SE2.
    $summary = foreach ($name in 'System.Text.Json','System.Text.Encodings.Web','System.IO.Pipelines') {
        $path = $refs[$name]
        if (!$path) { throw "Missing compiler reference for $name." }
        $package = $target.Keys | Where-Object { $_ -like "$name/*" -and $target[$_].runtime }
        if ($package) {
            $expected = Join-Path $gameDir "$name.dll"
            $product = (Get-Item -LiteralPath $expected).VersionInfo.ProductVersion.Split('+')[0]
            if ($path -ne $expected -or $package -ne "$name/$product") { throw "Expected $package from $gameDir, resolved $path." }
        } else {
            $product = [Reflection.AssemblyName]::GetAssemblyName($path).Version
            if ($path -notmatch '[\\/]Microsoft\.NETCore\.App\.Ref[\\/]' -or "net$($product.Major).$($product.Minor)" -ne $tfm) {
                throw "Expected the $tfm framework reference for $name, resolved $path."
            }
        }
        "$name $product"
    }
    $plugin = Get-Item -LiteralPath $build.Properties.TargetPath
    $harmony = Get-Item -LiteralPath "$out\bin\0Harmony.dll"
    $harmonyVersion = [Reflection.AssemblyName]::GetAssemblyName($harmony.FullName).Version
    Write-Host "$Project / SE2 $version / $tfm / Harmony $harmonyVersion / $($summary -join ', ')"

    foreach ($dir in @($plugin.DirectoryName) + $StageFolders) {
        $expectedFiles = @($plugin.Name, '0Harmony.dll')
        if ($dir -ne $plugin.DirectoryName) {
            if ((Get-Content -LiteralPath "$dir\built-for.txt" -Raw).Trim() -ne $version) { throw "Wrong game build in $dir." }
            if ($Project -in 'SE2VkbHosas','SE2DamageMfd') { $expectedFiles += 'SE2VkbHosas.dll','SE2DamageMfd.dll' }
            foreach ($file in $plugin,$harmony) {
                if ((Get-FileHash -LiteralPath "$dir\$($file.Name)").Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                    throw "Staged $dir\$($file.Name) differs from the checked Release build."
                }
            }
        }
        foreach ($dll in Get-ChildItem -LiteralPath $dir -File -Filter '*.dll') {
            if ($dll.Name -notin $expectedFiles) { throw "Unexpected DLL $($dll.FullName). Review before deployment." }
        }
    }
}

foreach ($edition in $StandardGame,$PlaytestGame) {
    & "$PSScriptRoot/Test-BuildingShortcuts.ps1" -Game $edition
}
$stages = @{}
if (!$SourceOnly) {
    $stages['SE2VkbHosas'] = $stages['SE2DamageMfd'] = @($StandalonePayload)
    $stages['SE2OCS'] = @("$SE2PLDirectory\Standard")
    $stages['SE2OCS.Playtest'] = @("$StandalonePayload\Playtest", "$SE2PLDirectory\Playtest")
}
$failures = foreach ($project in 'SE2VkbHosas','SE2DamageMfd','SE2OCS','SE2OCS.Playtest') {
    $game = if ($project -eq 'SE2OCS.Playtest') { $PlaytestGame } else { $StandardGame }
    try { Test-PluginDependencies $project $game ($stages[$project] ?? @()) }
    catch { "$project - $($_.Exception.Message)" }
}
if ($failures) { throw ($failures -join [Environment]::NewLine) }
if ($SourceOnly) { 'Both editions passed source checks. Staged files still need verification before deployment.' }
else { 'Both editions passed dependency and staged plugin checks for direct launch and SE2PL.' }
