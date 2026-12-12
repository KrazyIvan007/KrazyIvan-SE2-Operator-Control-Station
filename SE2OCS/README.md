# Combined SE2OCS plugin

`SE2OCS.dll` exposes one Space Engineers 2 plugin entry point. It compiles the controller and telemetry modules from their existing source directories. It uses the same profile, local telemetry, and desktop Control Panel commands as the standalone plugins.

## Build

From the source root, build with the .NET SDK and the Steam game's DLLs:

```powershell
dotnet build SE2OCS/SE2OCS.csproj -c Release "-p:Game2Dir=C:\path\to\SpaceEngineers2\Game2"
```

The project also accepts the `SE2Bin` MSBuild property. Keep `0Harmony.dll` beside the built `SE2OCS.dll`. The game supplies its own assemblies.

## Local test

In SE2PL, enable the combined plugin and disable the standalone `SE2VkbHosas` and `SE2DamageMfd` entries. Launch through SE2PL. If launching from the OCS desktop app, use **Launch through SE2PL**.

Add only `SE2OCS.dll` from the combined package to the loader. Leave `0Harmony.dll` in the same folder as a dependency. The combined plugin opens the installed desktop app once the game initializes. An already open app stays in use. Start a portable copy manually.

Use the same saved controller profile. In a local single-player save, confirm that controller input works, the desktop app receives MFD telemetry, and a Control Panel edit appears in-game. The combined plugin writes its log under `%APPDATA%\SpaceEngineers2\SE2OCS`.

## Catalog submission

Use `SE2OCS/SE2OCS.csproj` as the project path at the reviewed GitHub commit. The plugin package uses one game entry point and includes Harmony as its dependency. The Windows desktop app is distributed separately for the MFDs, Control Panel, and profile editor.
