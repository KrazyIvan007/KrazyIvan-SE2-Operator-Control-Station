# SE2OCS plugins and SE2PL submission

This folder is the local companion to the SE2OCS Windows installer. The
version and SHA-256 hashes in plugin-build.json identify the packaged
plugins. Use the same app version for local testing.

## Projects

- SE2VkbHosas/SE2VkbHosas.csproj handles controller input, profiles supplied
  by the desktop app, camera/head tracking, and ship Boost.
- SE2DamageMfd/SE2DamageMfd.csproj supplies in-game telemetry for the desktop
  MFDs, including Radio and native GPS, and bridges the native grid Control Panel. The Windows desktop app provides
  the UI and remains a separate install.

The release's Open Source Docs folder contains both project trees.

For bundled-plugin testing, launch from SE2OCS with the SE2PL Steam wrapper
disabled. For SE2PL testing, select both companion plugins in SE2PL and
launch from SE2PL or choose Launch through SE2PL in the desktop app when
Steam's SE2PL wrapper is configured. The SE2PL launch button saves the
profile and starts SE2 through Steam using the loader's plugin selections.
The normal launch button passes the bundled DLLs and checks for an active
SE2PL Steam wrapper before using that path.

For the combined test candidate, enable SE2OCS.dll and disable both
standalone entries. The candidate reuses the same saved profiles and
desktop telemetry interface. Confirm one combined plugin loads, then
check input, the MFD feed, and a Control Panel edit in a local save.
The combined test plugin opens the installed desktop app if it is closed. For a portable copy, start OCS manually. SE2PL distributes the game plugin independently of the Windows desktop installer.

## Catalog preparation

SE2PL reviews and builds GitHub source at a pinned commit and project
path. These local DLLs are for reference and testing. See
https://se2pl.dev/about and https://se2pl.dev/dashboard.

Repository: https://github.com/KrazyIvan007/KrazyIvan-SE2-Operator-Control-Station

For one listing, pin the full source commit for the release and use
`SE2OCS/SE2OCS.csproj` as the project path. The project compiles both
modules and declares its Harmony dependency. Set `Game2Dir` or `SE2Bin`
to the SE2 `Game2` reference folder when building locally. The catalog
build and source review are handled by SE2PL.

## Refresh with a local release

Run WindowsRelease/Stage-Plugin.ps1 against the verified desktop payload
with its app version and a Plugin destination. The helper copies and
verifies both DLLs and their shared dependency, then writes the build
manifest. Stage Plugin alongside the installer and include it in the
local publication script's AdditionalEntries. For a catalog update,
repeat the loader test and use the new public commit after the owner
authorizes the GitHub push and SE2PL submission.
