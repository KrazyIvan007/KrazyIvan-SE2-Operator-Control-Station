# Windows release files

Build **one SE2OCS Setup for Windows x64**. The same installation, settings and profiles serve both launch buttons on Home. Keep the installer ID and installation paths stable so upgrades find existing installations.

Generate the manual before building the self-contained win-x64 desktop project. Include both launch scripts, the manual and version stamp, patch notes, license and runtime notices, and music credits.

## Command Panel checks after an SE2 update

When Keen patches either edition, check **both** installations before the next package. Use a fresh check folder and the isolated desktop test build. Set `$standard` and `$playtest` to the two installed Game2 directories, `$checkApp` to the test EXE, `$report` to the new output directory and `$baseline` to the previous reviewed toolbar-icons.json. From the project root run the following in PowerShell with Python 3.10 or later.

```powershell
New-Item -ItemType Directory -Path $report -ErrorAction Stop | Out-Null
$env:SE2OCS_ICON_CHECK_ROOTS = "$standard;$playtest"
$check = Start-Process -FilePath $checkApp -ArgumentList "--check `"$report\panel`" command-panel" -WindowStyle Hidden -Wait -PassThru
if ($check.ExitCode) { throw 'Command Panel check failed' }
python .\WindowsRelease\check_toolbar_icons.py --standard $standard --playtest $playtest `
    --standard-build (Get-Item "$standard\SpaceEngineers2.exe").VersionInfo.FileVersion `
    --playtest-build (Get-Item "$playtest\SpaceEngineers2.exe").VersionInfo.FileVersion `
    --decode-report "$report\panel.icons.txt" --output $report --baseline $baseline
if ($LASTEXITCODE) { throw 'Review toolbar-review.txt and panel.icons.txt' }
```

For the first inventory only, omit `--baseline`. Review additions, removals, changed icon references, image hashes, new resource folders, missing direct art and new tile types. Resolve decoding failures, review changes and retain the accepted JSON as the next baseline. Check both game versions and keep the report with the build records. Counts cover vanilla candidates and scanned files. They do not prove that every item or runtime overlay displays correctly. Keep game artwork out of the installer.

In each edition, verify that row numbers switch rows without activating a slot, a tap on an icon selects it, the hand deselects, and holding a + slot lets you slide and release to choose a variant. Check a seated grid and the return to the character toolbar. Compare a modded slot and its overlays to SE2, including a packaged icon and an item with no readable icon. Verify the name fallback, mouse and touch cancellation, and that switching tabs stops toolbar requests. Record any untested cases separately.

## Packaging

Pass ReleaseVersion, PayloadDir, StandalonePayloadDir and ReleaseDir to Inno Setup. StandalonePayloadDir is the required internal folder for the direct-launch files. Include the separate retail input and telemetry plugins, the combined Multiplayer Play Test plugin in Playtest, the matching Harmony dependencies, notices and built-for.txt files. Keep these in the existing direct-launch folder.

The GitHub release contains one setup EXE and an optional ZIP with that same setup, manual and notes. [SE2PL](SE2PL-README.md) builds its own game plugins from the shared source revision. Both catalog entries use the same Windows app.

## Dependency checks before every deployment

Use PowerShell 7.2 or later from the source root. Restore the four plugin projects for the candidate revision first. The check rebuilds in `obj/dependency-check` using the existing restore data. It runs locally without starting SE2 or contacting a server.

1. Run `./WindowsRelease/Test-GameDependencies.ps1 -SourceOnly` for an early check. Supply `-StandardGame` and `-PlaytestGame` with the corresponding Steam `Game2` paths if they differ from the defaults.
2. Before uploading anything, run the full check against the exact plugin payload used to build the installer and the SE2PL staging directory containing `Standard` and `Playtest`. Replace the paths in this example with the candidate's folders.

   ```powershell
   ./WindowsRelease/Test-GameDependencies.ps1 -StandalonePayload './<version>-standalone-payload' -SE2PLDirectory './<staging>/SE2PL'
   ```

3. Record both SE2 build numbers, target frameworks, Harmony and JSON library versions, and the result with the release checks. Review any changes since the last deployment. Each edition uses its own SE2 runtime and dependencies. Check the build logs for any new warnings.
4. Resolve failures and rerun before deployment. The full check compares staged plugin and Harmony hashes, game version stamps and DLL contents against fresh builds. If an installer input changed, rebuild the installer and refresh its release hashes as well. Record in-game checks separately, including whether a second multiplayer client was tested.
