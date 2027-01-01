# KrazyIvan's SE2 Controls

SE2OCS is a Windows app that runs alongside **Space Engineers 2**. Its game plugins send live readings to the app and apply your controls in SE2. Configure dual sticks, HOTAS, pedals, wheels, panels, and gamepads for piloting ships and driving vehicles. Save your setup as a profile and launch SE2 with the included input and flight telemetry plugins.

[Download SE2OCS](https://github.com/KrazyIvan007/KrazyIvan-SE2-Operator-Control-Station/releases) · [SE2OCS.dev](https://se2ocs.dev/) · [Patch notes](VkbHosasControl/PATCH%20NOTES.md) · [Roadmap](ROADMAP.md) · [Feedback](https://se2ocs.dev/feedback/)

## Download and install

**Requirements:** 64-bit Windows and the Steam edition of Space Engineers 2. The installer includes the .NET desktop runtime, the SE2 input and flight telemetry plugins, and the Operator's Manual.

1. Open the **Releases** tab and download the latest **Windows x64 Setup EXE** or **Windows x64 Release ZIP**. If you choose the ZIP, extract it and run the included Setup EXE. The ZIP also contains the Operator's Manual.
2. Open **KrazyIvan's SE2 Controls** from Start. Setup also offers a desktop shortcut.
3. Open **Hardware setup**, choose the model for each slot, and click **Identify** while moving a control on that device.
4. Assign your axes, buttons, and hats. Click **Save Changes**. The same installation and profile support both Home buttons. **Launch SE2 Directly** uses the included plugins. **Launch through SE2PL** opens the optional SE2 Plugin Loader. Enable **SE2 Operator Control Station** in the loader for your game edition.

For updates, save changes, exit SE2 and click the version status at the bottom of Home. **Update OCS** checks the download against GitHub’s release checksum and opens Windows Setup. OCS closes when Setup starts. A newer public release makes the button pulse whenever SE2 is closed, even with Home motion disabled. Setup can back up existing profiles to a folder you choose. To uninstall, use **Windows Settings → Apps → Installed apps**. Profiles and backups stay in place.

## Features

- Open **Command Panel → Options** to choose and arrange tabs for this profile across all grids. The barred arrows move a tab to the top or bottom. The tabs and logo can sit on any edge. Choose your on-foot panel or disable automatic switching. Touch and Multiplayer Play Test support are experimental.
- **Command Panel Customizer** previews built-in screens with sample data and saves custom screens in a shared library. Add or remove panels to fit up to four instruments. Drag a divider to resize the two neighbors or double-click to balance them. **Save design** updates all profiles using that design.
- **Bridge** brings the interactive 3D ship, damage, controls, resources and route progress together. Add the 3D ship to a custom design. In **Engineering**, expand the ship views to inspect individual blocks.
- **Toolbar** is a standard tab. It follows the active seat or your on-foot toolbar. Tap a row number to switch rows without using a slot. Click or tap a slot to use it. Hold a **+** slot for half a second, slide to a block variant and release to choose it. Release outside the choices to cancel. The yellow heading follows the selection. OCS uses icons and overlays from SE2 for standard and modded slots, with the item name when the icon is unavailable. The offline preview uses samples. Toolbar support is experimental.
- Set **Always on top** per profile under **Options**. Restore a removed tab under **Available screens → Add → Apply to profile**. Use **Player Management → Toolbar States** to save or load character toolbars.
- Add **Button Panel** to assign OCS commands and SE2 actions with searchable icons. The matching game plugin handles game input. In Single Player or as the Multiplayer Play Test host, use buttons or keybinds to toggle ship thrusters, switch them on or off, lock or unlock landing gear, or toggle AutoLock on the occupied grid.
- Visual binding layouts and a Windows input detector for hardware and firmware variants.
- Axis reversal, dead zones, response curves, separate hat directions and center presses, and single, double and long presses.
- Whole-hat third-person camera orbit, zoom bindings, searchable SE2 actions, and a viewer for the game's keyboard and mouse bindings.
- Use **Profile Manager → Save Profile As** to make a new active copy of the current setup. You can also rename, back up or switch profiles. Open **Profiles → Import Bindings** for Star Citizen or Elite Dangerous. Add unlisted controllers under **Hardware Setup → Add Custom Hardware**.
- Direct Tobii tracking where supported, with OpenTrack UDP as a fallback. Tracking includes recenter and toggle bindings and separate options for ships, vehicles, and on foot.

- **OCS Keybindings → Custom Keybind Wizard** detects a key, button or hat direction. Choose a direct binding, name an SE2 action sequence, or combine keyboard shortcuts with OCS display commands. Add delays, review conflicts, and save the profile. Reuse named actions under **Custom**. Keep OCS open and SE2 focused during playback.
- Search for **SelectAdjacentTile** and map **Toolbar Left (+1)** and **Toolbar Right (-1)** to two buttons. Each SE2 analog action has both button directions. Physical axes retain their original range.
- VIRPIL throttle layouts include the MT-50CM2, MT-50CM3, MT-50CM4, CDT-VMAX, and VMAX Prime.

## Planning and monitoring

- **Grid Project Manager** estimates block counts, materials and power for a single deck. Preview layouts and save templates. Experimental **Copy to SE2** sends mapped blocks to the Single Player grid clipboard. Check access, conveyors and docking clearance in a Survival test save.
- **Player Management → Live Status** shows suit reserves, equipment, gravity and OCS-tracked time in the session and save.
- **Player Management → Toolbar States** saves multiple named sets of personal toolbars locally. Preview a page, then use **Load Toolbar State → Back Up and Load** in another save. The **Before last load** copy can restore the prior arrangement. Leave the toolbar alone while loading. Save-specific slots and unavailable definitions are skipped. Reload a set to repair missing icons. Cockpit action bars stay unchanged. Multiplayer Play Test support is experimental.
- **FPS Radar Options** offers Borderless, Edge, Bridge or Vector and **Show damaged blocks**. Real damaged or unfinished blocks blink pale yellow by default. Change the alert color with a preset or a hex value. Translucent conveyor paths include tees, bends, crosses, junctions, wall inserts, adapters and sorters. Disconnected conveyors pulse red. Projected plans are excluded. **Grid transparency** fades decks and walls from 0 to 100% to reveal embedded conveyors. The slider saves automatically per profile. In Multiplayer Play Test, nearby faction members appear with their names and distances when SE2 confirms membership (experimental).
- **Link to LCD** keeps saved Personal Notes live in Single Player or on a Play Test host’s own grid. Hosts can also link confirmed Faction Notes. The linking PC draws formatted pages, including colors, fonts, point sizes and lists. Other viewers see SE2’s native text. Treat linked content as public. Play Test linking is experimental.
- **Detailed Asteroid Scan.** Double-click an asteroid on Topo Radar or open **Detail Scan** for the nearest one. **Previous** and **Next** cycle through available scans. The cyan ring and scan number identify the visible asteroid on that MFD. Select **Heatmap** and enable **Show Ore Hotspots** to see estimated local ore abundance on the surface. Green, yellow and red indicate increasing estimates. In Multiplayer Play Test the colors show clusters of detector contacts only. Orbit the model to see the far side.
- **Mouse focus.** Alt-Tab out of SE2 to use the mouse on a flight MFD or FPS Radar. While the game has focus the displays keep updating and shortcut buttons still work.
- **Grid Management → OCS-LCDs** supports selected blocks, inventory quotas, endurance estimates and power rankings. Check the in-app command guide for limits.
- **Multiplayer Play Test guests** can try read-only Cargo while seated. Inventory totals depend on what SE2 shares through the terminal. The Detailed Asteroid Scan labels detector contacts. Amber estimates are limited to Single Player.
- **Autopilot** is experimental. Try it in a separate save. In Single Player or as host, **Take Me Home** can unlock a single connector, wait for the ship to settle and check the exit before lifting. On a steady descent, OCS measures braking thrust in the current orientation. **Face direction of travel** prioritizes a forward view unless rapid braking calls for a safe turn. Stay ready to use **CANCEL AUTOPILOT** or **Take Control**. See pages 21 and 32 of the manual.
- **Multiplayer flight** offers experimental seated Play Test guest flight with dampeners on when SE2 supplies enough ship and navigation data. Verify fuel and power separately. Under **Faction rendezvous**, choose a visible teammate, select **Check** and **Fly to player**. OCS stops short and brakes on contact loss. Take Me Home and crew alerts require the host in Play Test.
- **Docking Manager** pairs your ship with an enabled receiving connector. **Auto-dock near GPS** looks for eligible ports within 500 m and favors saved pairs. **Autopilot & Dock** is experimental in Single Player and for Multiplayer Play Test hosts. Hosts can use shared ports on non-hostile player grids when SE2 grants access. Keep the receiver parked and stay seated through the lock. Guests can use Landing Assist to dock manually.

## Control Panel

Open **Grid Management → Control Panel** while occupying a seat in a single-player save. Search by group, component, or type and combine category filters. Select multiple items with Ctrl-click or Shift-click. The ship map highlights the selected equipment. Rename equipment and groups, use **Bulk rename** for multiple components, and edit group membership. Click a selected group to deselect it. **Hide Components from Equip List** keeps a group's members in the group view and hides them from the main equipment list. Group expansion and visibility are remembered per seat for the app session.

The inspector exposes live settings for supported equipment, including power, battery mode, doors, lights, and wheels. Select one block to edit an LCD surface. **Configure toolbar** assigns or clears supported actions on block toolbar slots.

SE2OCS v1.6.40 targets Single Player 4.1.1.97 and Multiplayer Play Test 4.2.0.1570. Existing profiles remain compatible. If a profile cannot be loaded, select **Show compatibility details** for the file path and the reason.

The Mining MFD shows ore mass by type and bulk cargo fill above the drills. A plain click on a selected Grid Equipment row deselects it. The combined SE2PL plugin opens the installed desktop app when the game starts.

## Flight MFDs

Choose **Flight MFDs** below the Operator's Manual to open up to four floating displays. Use **Show All MFDs** or **Hide All MFDs** to control all four together. Choose Damage, Cargo, Systems, Radar, Topo Radar, Combat, Mining, Docked, Radio, Boost, Landing Assist or Autopilot independently for each window. The active profile automatically saves and restores each seat's display visibility, page, position, size, opacity, Always on top, filters, expanded rows, and scroll position. Select another saved profile during play to switch bindings without restarting SE2.

- **FPS Radar.** To reduce stutter near dense grids, large scans update at up to 10 or 15 Hz and use less temporary memory. Smaller scans return to the configured rate. Show FPS MFD now switches to Hide FPS MFD in MFD Home and Player Management.
- **Grid Production Manager.** Select Smelters, Assemblers, Refineries, Fabricators and Gearforges by type. Check machines for automation. Use Ctrl or Shift to select rows and apply machine quotas independently of grid targets. Both compare against shared stock. Progression limits automation to unlocked machines and the parts and ingredients needed by unlocked blocks. Creative lists all supported machine recipes. Use Add another LCD to stream Auto Production to multiple screens. OCS counts cargo, machine outputs and queued work, including selected container targets when sorting is on. Enabled production and Grid LCD streams continue without a pilot and resume on load. Choose Save and Start once for older plans. Pause preserves queued work. Stop Stream restores the previous display. Experimental in Single Player and for Multiplayer Play Test hosts.
- **O₂/H₂ Management.** Check generator power and tank levels for each gas. Switching selected generators affects both gases. Use Add another LCD in gas and power management to stream to multiple screens.
- **Power Management.** Compare generation by source, demand, battery discharge and spare capacity. Mixed settings change only when edited. Switch selected blocks on or off and choose Charge, Auto or Discharge for batteries. Power and gas include mechanical subgrids. Production keeps separate plans per grid. All three managers exclude grids linked only by connectors. Use Single Player or the Play Test host.
- **Set Default View** saves the camera angle, pan and zoom on Topo Radar and Docking View. Topo Radar uses this default for new grids in the profile. Docking View saves a separate view for each MFD and the Command Panel at the current seat. Double-click empty space to return to the saved view.
- **Cargo** shows item totals across all reported inventories above the expandable container list. Filters only hide container rows. The bulk gauge counts eligible cargo and transfer inventories on the active grid. **Docked** shows direct, locked connector connections. Transfer readings require a verified flow and show **N/A** when unavailable.
- **Grid Management → Grid Cargo Manager** moves items between connected containers in Single Player and experimentally for Multiplayer Play Test hosts. Set a stocking target to draw surplus from another container with the same rule. OCS preserves the source reserve. Check the status line and conveyor connection if nothing moves. Guests can view reported cargo but cannot run sorting.
- **Systems** reports flight estimates and available mechanical, antenna, dampener, connector, and landing gear states. Speed follows a verified game unit selection. Distance and mass use metric units when no verified selection is available. **Damage** shows detailed top and side silhouettes of the active grid.
- **Combat** identifies the targeted grid and separates loaded, reserve, and reachable compatible cargo ammunition. **Mining** reports each drill's operating state. Unavailable readings show **N/A**.
- **MFD appearance** offers Borderless, Edge, Bridge and Vector. Choose the menu position for each display. Existing bezel choices migrate to their closest match.
- **Radar** adds 100 m and 250 m ranges, an editable contact palette, jagged ore markers, and a Large class starting at 90 m. An in-range target stays visible even when a contact filter would hide it. The default target colors are yellow for a lock, purple for an observed seated player, and bright pink for both. Apply palette changes from Flight MFD Setup to save them across the active profile's seats. **Above Ground Level**, **Planet**, and **Sector** appear when resolved. The **System** reading reports when its data is unavailable.

- **Combat** adds Crosshair, Ship Forward, and Off readout modes, with a bindable 5°–45° scan.
- **Radio** lists broadcasts the ship antenna can receive. Select which frequencies to follow on Radar or save a broadcaster's current position as a native GPS point.
- **Player Management → GPS** opens the waypoint list for the current save. Search by name or sector, and use the sector checkboxes to narrow the list. The active profile remembers your selections per world. Use **Show All in Game** and **Hide All in Game** to change personal waypoint visibility in the current save. Active waypoints appear as light-gray octagons on Radar.
- **Boost** uses the exact ship group **Boost Thrusters**. Enable the panel's reserve control, then hold the **Boost** binding while commanding translation. Reserve thrust follows throttle or stick position in the commanded direction. The grouped reserves stay off until used while Boost is enabled.

Use **MFD bindings** to assign shortcuts for each display using the keyboard, a controller button, or a combination of controller buttons. Review any conflicts, then select **Save Changes**. Launch SE2 directly or through SE2PL from Home and enter a cockpit to see the live feed.

## Import controller bindings from another game

In **Profile Manager → Import Bindings from another game**, select your exported Star Citizen XML or Elite Dangerous .binds file. Match each source device to the correct hardware slot, especially with two sticks. You can detect controls before or after importing. **Matched** means the active profile already knows that control. **Detect** means the new profile still needs a physical input.

Choose **Load this profile after import** or load the new profile in **Profiles**. Under **OCS Keybindings**, select each controller. Detect remaining controls on its diagram or use **Imported inputs → Detect input** to explicitly pair a row. For a previously imported profile with blank assignments, use **Match detected inputs** on that device. Start centered, then move the axis in the direction shown. Review the actions, check **Reverse axis** if needed and choose **Save changes to profile**. The original profile stays separate. Unsupported bindings, keyboard, mouse and modifier combinations need manual setup.

For a ministick, open its hat editor and select **Custom analog axes**. Assign complete axes or set separate actions for left, right, up and down. Center click works independently in all modes when the controller sends a button or key. **Toggle Speed Limiter (Control Seat / Cockpit)** controls the grid’s SE2 limiter. Check its live status on Systems or beside Ship Speed on Radar.

## Compatibility and feedback

VKB dual sticks and a GNX SEM have been used in-game. Other model and firmware combinations still need testing. Elite Dangerous import has been tested with a sample bindings file. Tobii 6 still needs live-device validation, and native TrackIR input is pending.

If a control behaves differently from its diagram, open an issue with your SE2 Controls and SE2 versions, the exact peripheral model, the switch position or input you tried, and what the app detected. A screenshot of that binding view helps.

This is an independent community project for Space Engineers 2. Space Engineers 2 belongs to Keen Software House. Third-party assets and dependencies remain subject to their respective terms.

## Build on Windows

Install the .NET 10 SDK and the Steam edition of Space Engineers 2. From the GitHub source checkout, use PowerShell to run `Build.ps1`. The script locates the game in Steam. Pass `-Game2Dir` to specify the installed game's `Game2` directory yourself. The game supplies the references required by the controller and MFD plugins.

The public source tree uses placeholder artwork. See the [asset inventory](ASSET-INVENTORY.md) and the [third-party notes](THIRD-PARTY.md) for details. Windows release downloads are published under **Releases**.

To generate the manual before building, install Python with ReportLab and Pillow, then run `python VkbHosasControl/Build-Manual.py`. See [SE2PL build instructions](WindowsRelease/SE2PL-README.md) for the separate Play Test project and [Windows release checks](WindowsRelease/README.md) for dependency checks.

## Data use

Profiles and plugin logs are stored under `%APPDATA%\SpaceEngineers2`. Crash reports are written to **Documents > SE2 Controls > Crash Logs**. The MFD plugin writes cockpit readings to a local temporary file, and the optional OpenTrack receiver uses the computer's loopback address. The app reads the binding file you choose when importing another game's controls. Review profiles and logs for personal paths and device details before attaching them to a public issue.

## License

Copyright (c) 2026 KrazyIvan. The original SE2 Controls source is available under the [MIT License](LICENSE). Third-party components retain their own terms and notices.
