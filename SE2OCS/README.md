# SE2OCS on SE2 Plugin Loader

Download and install the **SE2PL edition** of the OCS desktop installer from the [official GitHub Releases page](https://github.com/KrazyIvan007/KrazyIvan-SE2-Operator-Control-Station/releases). The desktop app is required for bindings, MFDs, and Grid Management.

In SE2PL, enable **SE2 Operator Control Station** and launch the selected game edition. SE2PL builds, installs, and updates both plugin variants. The desktop installer contains the app and its Windows runtime.

| Game edition | Catalog build | Project path | Main DLL |
| --- | --- | --- | --- |
| Regular SE2 | Standard | `SE2OCS/SE2OCS.csproj` | `SE2OCS.dll` |
| Multiplayer Playtest | Build for SE2 Playtest Beta | `SE2OCS.Playtest/SE2OCS.Playtest.csproj` | `SE2OCS.dll` |

Submit both versions to the same listing with the same full GitHub commit SHA. The Playtest project explicitly enables the Playtest adapter. The plugin can open an installed OCS app and records the GitHub Releases link if the desktop app is absent.

The separately labeled Standalone installer uses the game's direct launch route. For catalog use, choose the SE2PL desktop-only installer.
