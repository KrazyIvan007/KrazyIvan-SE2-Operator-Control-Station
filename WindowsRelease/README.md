# Windows release files

Build **one SE2OCS Setup for Windows x64**. The same installation, settings and profiles serve both launch buttons on Home. Keep the installer ID and installation paths stable so upgrades find existing installations.

Generate the manual before building the self-contained win-x64 desktop project. Include both launch scripts, the manual and version stamp, patch notes, license and runtime notices, and music credits.

Pass ReleaseVersion, PayloadDir, StandalonePayloadDir and ReleaseDir to Inno Setup. StandalonePayloadDir is the required internal folder for the direct-launch files. Include the separate retail input and telemetry plugins, the combined Multiplayer Play Test plugin in Playtest, the matching Harmony dependencies, notices and built-for.txt files. Keep these in the existing direct-launch folder.

The GitHub release contains one setup EXE and an optional ZIP with that same setup, manual and notes. [SE2PL](SE2PL-README.md) builds its own game plugins from the shared source revision. Both catalog entries use the same Windows app.
