# Before each patch, verify that the Eye Tracker Setup Game Hub link still opens an official Tobii page
# with a current Game Hub download. Check that Direct Tobii offers it when the runtime is missing
# or cannot be loaded, and that a working feed hides the button.
# Verify that the TrackIR 5 setup button opens the current official NaturalPoint software downloads.
# Before publishing, review <AppRoot>\README.md, the user-maintained GitHub README.
# Edit that file when features, compatibility, or setup and update steps change.
# Tell the user when it changed so they can upload it to GitHub.

param(
    [Parameter(Mandatory)][string]$AppRoot,
    [Parameter(Mandatory)][string]$ReleaseFolder,
    [Parameter(Mandatory)][version]$Version,
    [Parameter(Mandatory)][version]$PreviousVersion,
    [Parameter(Mandatory)][ValidatePattern('^\d{4}-\d{2}-\d{2}$')][string]$ArchiveDate,
    [string[]]$AdditionalEntries = @()
)
$ErrorActionPreference = 'Stop'
if ($Version -le $PreviousVersion) { throw 'The release version must be newer than the previous version.' }
$root = (Resolve-Path -LiteralPath $AppRoot).Path.TrimEnd('\')
$final = Join-Path $root 'Final'
$old = Join-Path $root 'OLD'
foreach ($path in $root,$final,$old) {
    $item = Get-Item -LiteralPath $path -Force
    if (!$item.PSIsContainer -or $item.FullName -ne $path -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected release location: $path"
    }
}
$archiveId = [Guid]::NewGuid().ToString('N').Substring(0,8)
$archive = Join-Path $old "$ArchiveDate-v$PreviousVersion-$archiveId"
$staging = Join-Path $root "Final.stage-$Version"
foreach ($path in $archive,$staging) {
    if (Test-Path -LiteralPath $path) { throw "Path already exists: $path" }
}
$previousSetup = "KrazyIvan-SE2-Controls-$PreviousVersion-Windows-x64-Setup.exe"
if (!(Test-Path -LiteralPath (Join-Path $final $previousSetup) -PathType Leaf)) {
    throw "Final does not contain $previousSetup."
}
$names = @(
    "KrazyIvan-SE2-Controls-$Version-Windows-x64-Setup.exe",
    "KrazyIvan-SE2-Controls-$Version-Windows-x64.zip",
    "Operator's Manual.pdf",
    'PATCH NOTES.md'
)
$release = (Resolve-Path -LiteralPath $ReleaseFolder).Path
$files = foreach ($name in $names) {
    $file = Get-Item -LiteralPath (Join-Path $release $name)
    if ($file.PSIsContainer -or !$file.Length) { throw "Empty or invalid release file: $name" }
    $file
}
if ((Test-Path -LiteralPath (Join-Path $release 'Plugin') -PathType Container) -and 'Plugin' -notin $AdditionalEntries) {
    $AdditionalEntries += 'Plugin'
}

$extras = foreach ($name in $AdditionalEntries) {
    if ($name -ne [IO.Path]::GetFileName($name) -or $name -in '.', '..' -or $name -in $names) {
        throw "Invalid extra release entry: $name"
    }
    $entry = Get-Item -LiteralPath (Join-Path $release $name) -Force
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Release entry is a reparse point: $name"
    }
    $entry
}
function Get-ReleaseManifest([string]$directory) {
    foreach ($item in (Get-ChildItem -LiteralPath $directory -Force -File -Recurse | Sort-Object FullName)) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Release contains a reparse point: $($item.FullName)"
        }
        $relative = $item.FullName.Substring($directory.Length + 1)
        "$relative $((Get-FileHash -LiteralPath $item.FullName).Hash)"
    }
}
$previous = @(Get-ReleaseManifest $final)
$null = New-Item -ItemType Directory -Path $staging
foreach ($entry in @($files) + @($extras)) {
    if ($entry) { Copy-Item -LiteralPath $entry.FullName -Destination $staging -Recurse -Force }
}
$staged = @(Get-ReleaseManifest $staging)
foreach ($line in $staged) {
    $separator = $line.LastIndexOf(' ')
    $relative = $line.Substring(0, $separator)
    $expectedHash = (Get-FileHash -LiteralPath (Join-Path $release $relative)).Hash
    if ($expectedHash -ne $line.Substring($separator + 1)) { throw "Staged file differs: $relative" }
}
Move-Item -LiteralPath $final -Destination $archive
try {
    Move-Item -LiteralPath $staging -Destination $final
} catch {
    if (!(Test-Path -LiteralPath $final)) { Move-Item -LiteralPath $archive -Destination $final }
    throw
}
if (Compare-Object $previous @(Get-ReleaseManifest $archive)) {
    throw 'Archived file manifest differs from the previous release.'
}
if (Compare-Object $staged @(Get-ReleaseManifest $final)) {
    throw 'Published file manifest differs from the staged release.'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archiveZip = Join-Path $archive "SE2OCS-v$PreviousVersion-archive.zip"
$zip = [IO.Compression.ZipFile]::Open($archiveZip, 'Create')
try {
    foreach ($line in $previous) {
        $separator = $line.LastIndexOf(' ')
        $relative = $line.Substring(0, $separator)
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $archive $relative),
            $relative.Replace('\', '/'), [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $zip.Dispose() }
$zip = [IO.Compression.ZipFile]::OpenRead($archiveZip)
try {
    foreach ($line in $previous) {
        $separator = $line.LastIndexOf(' ')
        $relative = $line.Substring(0, $separator)
        $entry = $zip.GetEntry($relative.Replace('\', '/'))
        if (!$entry) { throw "Archive ZIP is missing $relative" }
        $stream = $entry.Open()
        try {
            if ((Get-FileHash -InputStream $stream).Hash -ne $line.Substring($separator + 1)) {
                throw "Archive ZIP verification failed for $relative"
            }
        } finally { $stream.Dispose() }
    }
} finally { $zip.Dispose() }
"Archived v$PreviousVersion to $archiveZip"
"Published v$Version to $final"
