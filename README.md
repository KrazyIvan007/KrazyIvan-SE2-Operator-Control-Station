# KrazyIvan's SE2 Controls

A Windows control station for **Space Engineers 2**. Configure dual sticks, HOTAS, pedals, wheels, panels, and gamepads for piloting ships and driving vehicles. Save your setup as a profile and launch SE2 with the included input and flight telemetry plugins.

## Download and install

**Requirements:** 64-bit Windows and the Steam edition of Space Engineers 2. The installer includes the .NET desktop runtime, the SE2 input and flight telemetry plugins, and the Operator's Manual.

1. Open the **Releases** tab and download the latest Windows x64 Setup EXE. If you download the release ZIP instead, extract it and run Setup inside.
2. Open **KrazyIvan's SE2 Controls** from Start. Setup also offers a desktop shortcut.
3. Open **Hardware setup**, choose the model for each slot, and click **Identify** while moving a control on that device.
4. Assign your axes, buttons, and hats. Click **Save Changes**, then **Launch Space Engineers 2**.

For an update, close the app and game, then run the newer installer over the existing installation. Setup can back up existing profiles to a folder you choose. To uninstall, use **Windows Settings → Apps → Installed apps**. Profiles and backups stay in place.

## Features

- Visual binding layouts and a Windows input detector for hardware and firmware variants.
- Axis reversal, dead zones, response curves, separate hat directions and center presses, and single- and double-press actions.
- Whole-hat third-person camera orbit, zoom bindings, searchable SE2 actions, and a viewer for the game's keyboard and mouse bindings.
- Profile Manager for creating, renaming, backing up, and switching hardware and binding profiles.
- Direct Tobii tracking where supported, with OpenTrack UDP as a fallback. Tracking includes recenter and toggle bindings and separate options for ships, vehicles, and on foot.

- Hardware buttons and POV directions can send Ctrl, Shift, and Alt combinations in SE2. Select a detected input, then open **Send keyboard shortcut** to assign single or double press.
- VIRPIL throttle layouts include the MT-50CM2, MT-50CM3, MT-50CM4, CDT-VMAX, and VMAX Prime.

## Flight MFDs

Choose **Flight MFDs** below the Operator's Manual to open up to four floating displays before launch or during flight. Use **Show All MFDs** or **Hide All MFDs** to control all four together. Every window can show Damage, Cargo, Systems, or Radar independently, even when another window shows the same page. Each profile restores which windows were open, their pages, positions, sizes, opacity, Always on top, and radar ranges. Radar uses burnt-orange rings for ore deposits and green, white, and red triangles for friendly, neutral, and hostile grids. Use the checkboxes on each Radar tab to hide contact types independently.

Use **MFD bindings** to assign shortcuts for each display using the keyboard, a controller button, or a combination of controller buttons. Review any conflicts, then select **Save Changes**. Start SE2 using **Launch Space Engineers 2** to load both plugins, and enter a cockpit to see the live feed.

## Import controller bindings from another game

In **Profile Manager**, choose **Import Bindings from another game**. Select **Star Citizen** or **Elite Dangerous**, then choose a saved scheme or browse to its folder. Match each source device to a hardware slot, create the new profile, and open **Imported inputs** for that slot. Use **Detect input** on each physical control before its SE2 assignment appears.

The importer proposes the closest available SE2 controller actions. Keyboard, mouse, and modifier combinations require manual setup.

## Compatibility and feedback

VKB dual sticks and a GNX SEM have been used in-game. Other model and firmware combinations still need testing. Elite Dangerous import has been tested with a sample bindings file. Tobii 6 still needs live-device validation, and native TrackIR input is pending.

If a control behaves differently from its diagram, open an issue with your SE2 Controls and SE2 versions, the exact peripheral model, the switch position or input you tried, and what the app detected. A screenshot of that binding view helps. If the app closes unexpectedly, look in **Documents → SE2 Controls → Crash Logs**. Review the newest report for personal information before attaching it to a public issue.

This is an independent community project for Space Engineers 2. Space Engineers 2 belongs to Keen Software House. Third-party assets and dependencies remain subject to their respective terms.

## Build on Windows

Install the .NET 10 SDK, including the Windows desktop build tools, and the Steam edition of Space Engineers 2. Install the .NET 9 targeting pack if it is unavailable through your SDK or NuGet feed. The game installation supplies the game and SharpDX assembly references. Keep them in the Steam installation.

From this folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
```

The script discovers the game in Steam. For a custom location, pass `-Game2Dir` with the path to the game's `Game2` directory. The three projects restore their .NET dependencies through NuGet. The build targets the retail Steam game and was prepared against build 4.0.0.3169.

To bundle the manual and run the desktop smoke checks, install Python and ReportLab, then run `python .\VkbHosasControl\Build-Manual.py`. Rebuild the desktop app after generating the manual. Run `KrazyIvan.SE2Controls.exe --check <absolute-path-to-screenshot.png>` from the desktop build output to run the smoke checks without launching SE2. The installer definition is `WindowsRelease/Installer.iss`. Its Inno Setup build expects absolute `PayloadDir` and `ReleaseDir` definitions and a version passed as `ReleaseVersion`. A release payload contains the self-contained Windows desktop publish output, the generated manual, and an `SE2VkbHosas` subfolder with both plugin DLLs, Harmony and its license, Steam discovery, the packaged launcher, and a `built-for.txt` matching the game version. Keep built installers as GitHub Release assets.

## Source artwork

The source tree uses neutral placeholder images. The [asset inventory](ASSET-INVENTORY.md) lists their resource names. See the [third-party notes](THIRD-PARTY.md) for dependency and redistribution information.

## Data use

The app reads controller input, configured keyboard shortcuts, and SE2 control settings. It reads another game's exported controls when you choose to import them. Profiles and plugin logs are stored locally under `%APPDATA%\SpaceEngineers2`. Crash reports are written to Documents under `SE2 Controls\Crash Logs`. The flight telemetry plugin writes the MFD feed to the user's temporary folder. The optional OpenTrack receiver listens on the local loopback address. The app can start Steam and open documentation links when requested.

See [third-party notes](THIRD-PARTY.md) for separate software and runtimes. If you attach a crash report or profile to a public issue, review it for personal paths and device details first.

## License

Copyright (c) 2026 KrazyIvan. The original SE2 Controls source in this repository is available under the [MIT License](LICENSE). The third-party components retain their own [licenses and notices](THIRD-PARTY.md).

The public source snapshot uses placeholder artwork. The previously published Windows installer contains the original release artwork. See the [asset inventory](ASSET-INVENTORY.md) for which images were replaced.
