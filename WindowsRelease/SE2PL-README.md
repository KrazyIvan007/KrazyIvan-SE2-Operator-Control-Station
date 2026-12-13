# SE2PL submission

Repository https://github.com/KrazyIvan007/KrazyIvan-SE2-Operator-Control-Station

Project path `SE2OCS/SE2OCS.csproj`

Version v1.5.0

Multiplayer Playtest support is now included in the OCS desktop installer alongside regular SE2. The OCS launch chooser starts the separate Playtest with its matching bundled plugin.

Submit the full Git commit SHA after the source is public on GitHub. The project builds one regular-game plugin containing the controller and telemetry modules. The separate MP Playtest plugin is bundled in the desktop installer.

Publish the stable GitHub release with `KrazyIvan-SE2-Controls-1.5.0-Windows-x64-Setup.exe` before enabling the catalog entry. The plugin asks before installing or updating. It verifies the official release asset against the SHA-256 digest GitHub provides before handing off to Setup.

For local verification, the combined DLL and the standalone plugin ZIP are staged separately. Enable only the combined SE2OCS entry when testing through SE2PL.
