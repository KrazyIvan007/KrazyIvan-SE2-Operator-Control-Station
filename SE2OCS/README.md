# SE2 Operator Control Station and SE2 Plugin Loader

Install SE2OCS once from [GitHub Releases](https://github.com/KrazyIvan007/KrazyIvan-SE2-Operator-Control-Station/releases). Both Home buttons use the same app and profile. You can switch routes without reinstalling OCS.

- **Launch SE2 Directly** uses the game plugins included in Setup. Remove any SE2PL wrapper from that edition’s Steam Launch Options before using direct launch.
- **Launch through SE2PL** opens the optional [SE2 Plugin Loader](https://se2pl.dev/download). Install the loader separately. Enable **SE2 Operator Control Station** in the loader and choose your game edition. SE2PL installs and updates its own game plugin.

## Catalog projects

Submit both variants to the same listing with the same reviewed GitHub commit. The catalog plugin can open the installed app when SE2 starts.

| Game edition | Catalog build | Project path | Main DLL |
| --- | --- | --- | --- |
| Single Player | Standard | SE2OCS/SE2OCS.csproj | SE2OCS.dll |
| Multiplayer Play Test | Build for SE2 Playtest Beta | SE2OCS.Playtest/SE2OCS.Playtest.csproj | SE2OCS.dll |

Each project exposes one entry point. Use the matching game assemblies for each build and keep 0Harmony.dll beside SE2OCS.dll. Do not enable the separate direct-launch plugins alongside the combined plugin.
