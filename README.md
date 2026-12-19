# KrazyIvan's SE2 Operator Control Station

SE2OCS v1.6.0 is a Windows x64 companion for Space Engineers 2. Configure controllers, monitor your ship and manage a grid from a second display. This version targets Single Player 4.1.1.97 and Multiplayer Play Test 4.2.0.1565.

## Install once and launch from Home

Get SE2OCS Setup for Windows x64 and the Operator’s Manual from [GitHub Releases](https://github.com/KrazyIvan007/KrazyIvan-SE2-Operator-Control-Station/releases). The installer includes the app, Windows runtime and direct-launch plugins. Both launch buttons use the same installation and profile. Close SE2 and OCS before updating. Setup offers a profile backup.

- **Launch SE2 Directly** uses the included plugins. Choose Single Player or Multiplayer Play Test. Remove any SE2PL Steam launch wrapper for that edition before using direct launch.
- **Launch through SE2PL** opens the optional [SE2 Plugin Loader](https://se2pl.dev/download). Install the loader separately, enable **SE2 Operator Control Station** there and select the matching game edition. The loader manages its own plugins.

## Get started

1. Open **Hardware Setup**, identify your devices and assign inputs in **OCS Keybindings**. Digital controls support single, double and long presses. Use **SE2 Keybinds** for the game's own keyboard and mouse controls.
2. Open **MFD Setup and Options** and choose up to four flight displays. Drag a side divider to resize vertical page buttons. In space, open **Topo Radar → Inspect Scan** and use **Show Ore Hotspots** to enable the same display’s Radar ore filter. In Single Player, name a personal GPS marker on the sampled asteroid surface. In Multiplayer Play Test, copy the coordinates. Find your GPS list in **Player Management → GPS**.
3. Use **Stream to Cockpit** for live graphical displays in Single Player. Multiplayer Play Test adds experimental pilot-only graphics on the current seat. Use **Grid Management** to manage equipment, prepare LCD images and video loops, or design reusable OCS-LCDs layouts. Custom media is local to your PC.
4. Try **Autopilot** on a separate save. Check the route and bind **Cancel Autopilot** before departure. **Take Me Home** is experimental and runs flight checks automatically. **Escape Gravity** needs no GPS. OCS slows toward a target 250 m above verified terrain when clearance permits. Space approaches retain your configured hull clearance. Estimates, obstacle detection, upright recovery and crew warnings depend on available telemetry and ship capability. Take over for landing and docking. See manual page 21.

See the [patch notes](VkbHosasControl/PATCH%20NOTES.md) and [roadmap](ROADMAP.md). Report an issue through [SE2OCS feedback](https://se2ocs.dev/feedback/) or support development on [Patreon](https://www.patreon.com/cw/KIVLogics).

## Build on Windows

Install the .NET 10 SDK and the Steam edition of Space Engineers 2. From the GitHub source checkout, use PowerShell to run `Build.ps1`. The script locates the game in Steam. Pass `-Game2Dir` to specify the installed game's `Game2` directory yourself. The game supplies the references required by the controller and MFD plugins.

The public source tree uses placeholder artwork. See the [asset inventory](ASSET-INVENTORY.md) and the [third-party notes](THIRD-PARTY.md) for details. Windows release downloads are published under **Releases**.

For the separate Play Test project and plugin paths see [SE2PL instructions](WindowsRelease/SE2PL-README.md). To generate the PDF, install Python with ReportLab and Pillow and run `python VkbHosasControl/Build-Manual.py` before building.

## Data use

Profiles and plugin logs are stored under `%APPDATA%\SpaceEngineers2`. Crash reports are written to **Documents > SE2 Controls > Crash Logs**. The MFD plugin writes cockpit readings to a local temporary file, and the optional OpenTrack receiver uses the computer's loopback address. The app reads the binding file you choose when importing another game's controls. Review profiles and logs for personal paths and device details before attaching them to a public issue.

## License

Copyright (c) 2026 KrazyIvan. The original SE2 Controls source is available under the [MIT License](LICENSE). Third-party components retain their own terms and notices.
