# KrazyIvan's SE2 Operator Control Station

A Windows control station for **Space Engineers 2**. Configure dual sticks, HOTAS, pedals, wheels, panels, and gamepads for piloting ships and driving vehicles. Save your setup as a profile and launch SE2 with the included input and flight telemetry plugins.

## Download and install

**Requirements:** 64-bit Windows and the Steam edition of Space Engineers 2. The installer includes the .NET desktop runtime, the SE2 input and flight telemetry plugins, and the Operator's Manual.

1. Open the **Releases** tab and download the latest **Windows x64 Setup EXE** or **Windows x64 Release ZIP**. If you choose the ZIP, extract it and run the included Setup EXE. The ZIP also contains the Operator's Manual.
2. Open **KrazyIvan's SE2 Controls** from Start. Setup also offers a desktop shortcut.
3. Open **Hardware setup**, choose the model for each slot, and click **Identify** while moving a control on that device.
4. Assign your axes, buttons, and hats. Click **Save Changes**, then **Launch Space Engineers 2**. If Steam is configured to launch SE2 through SE2PL, choose **Launch through SE2PL** in OCS. In SE2PL, enable the single combined SE2OCS listing. It can start the installed desktop app or offer to install or update it from GitHub.

For an update, close the app and game, then run the newer installer over the existing installation. Setup can back up existing profiles to a folder you choose. To uninstall, use **Windows Settings → Apps → Installed apps**. Profiles and backups stay in place.

## Features

- Visual binding layouts and a Windows input detector for hardware and firmware variants.
- Axis reversal, dead zones, response curves, separate hat directions and center presses, and single- and double-press actions.
- Whole-hat third-person camera orbit, zoom bindings, searchable SE2 actions, and a viewer for the game's keyboard and mouse bindings.
- Profile Manager for creating, renaming, backing up, and switching profiles. Use **Import Star Citizen / Elite Dangerous Bindings** beside **Add Custom Hardware** to start an import.
- Direct Tobii tracking where supported, with OpenTrack UDP as a fallback. Tracking includes recenter and toggle bindings and separate options for ships, vehicles, and on foot.

- Hardware buttons and POV directions can send Ctrl, Shift, and Alt combinations in SE2. Select a detected input, then open **Send keyboard shortcut** to assign single or double press.
- VIRPIL throttle layouts include the MT-50CM2, MT-50CM3, MT-50CM4, CDT-VMAX, and VMAX Prime.

## Control Panel

Open **Grid Management** from Home, then select **Control Panel** while occupying a seat in a single-player save. Search by group, component, or type and combine category filters. Select multiple items with Ctrl-click or Shift-click. The ship map highlights the selected equipment. Rename equipment and groups, use **Bulk rename** for multiple components, and edit group membership. Click a selected group to deselect it. **Hide Components from Equip List** keeps a group's members in the group view and hides them from the main equipment list. Group expansion and visibility are remembered per seat for the app session.

The inspector exposes live settings for supported equipment, including power, battery mode, doors, lights, and wheels. Select one block to edit an LCD surface or a programmable block script. **Configure toolbar** assigns or clears supported actions on block toolbar slots.

SE2OCS v1.5.0 was built against regular SE2 4.1.1.97 and the separate Multiplayer Playtest 4.2.0.1559. Existing profiles remain compatible. If a profile cannot be loaded, select **Show compatibility details** for the file path and the reason.

The Mining MFD shows ore mass by type and bulk cargo fill above the drills. A plain click on a selected Grid Equipment row deselects it. The combined SE2PL test plugin opens the installed desktop app when the game starts.

## Flight MFDs

Choose **Flight MFDs** below the Operator's Manual to open up to four floating displays. Use **Show All MFDs** or **Hide All MFDs** to control all four together. Choose Damage, Cargo, Systems, Combat, Mining, Radar, Connected Grids, Radio, GPS, or Boost independently for each window. The active profile automatically saves and restores each seat's display visibility, page, position, size, opacity, Always on top, filters, expanded rows, and scroll position. Select another saved profile during play to switch bindings without restarting SE2.

- **Cargo** lists expandable item inventories by type. The total counts eligible cargo and transfer inventories on the active grid. **Connected Grids** shows direct, locked connector connections. Transfer readings require a verified flow and show **N/A** when unavailable.
- **Systems** reports flight estimates and available mechanical, antenna, dampener, connector, and landing gear states. Speed follows a verified game unit selection. Distance and mass use metric units when no verified selection is available. **Damage** shows detailed top and side silhouettes of the active grid.
- **Combat** identifies the targeted grid and separates loaded, reserve, and reachable compatible cargo ammunition. **Mining** reports each drill's operating state. Unavailable readings show **N/A**.
- **MFD appearance** offers five recessed cockpit bezels, including the deep Retro Terminal housing, and the standard outline. Place the page buttons at the top, bottom, left, right, or on both sides. Each display saves its choices with the seat layout.
- **Radar** adds 100 m and 250 m ranges, an editable contact palette, jagged ore markers, and a Large class starting at 90 m. An in-range target stays visible even when a contact filter would hide it. The default target colors are yellow for a lock, purple for an observed seated player, and bright pink for both. Apply palette changes from Flight MFD Setup to save them across the active profile's seats. **Above Ground Level**, **Planet**, and **Sector** appear when resolved. The **System** reading reports when its data is unavailable.

- **Combat** adds Crosshair, Ship Forward, and Off readout modes, with a bindable 5°–45° scan.
- **Radio** lists broadcasts the ship antenna can receive. Select which frequencies to follow on Radar or save a broadcaster's current position as a native GPS point.
- **GPS** edits the active single-player save's waypoints. Search by name or sector, and use the sector checkboxes to narrow the list. The active profile remembers your selections per world. Use **Show All in Game** and **Hide All in Game** to change personal waypoint visibility in the current save. Active waypoints appear as light-gray octagons on Radar.
- **Boost** uses the exact ship group **Boost Thrusters**. Enable the panel's reserve control, then hold the **Boost** binding while commanding translation. Reserve thrust follows throttle or stick position in the commanded direction. The grouped reserves stay off until used while Boost is enabled.

Use **MFD bindings** to assign shortcuts for each display using the keyboard, a controller button, or a combination of controller buttons. Review any conflicts, then select **Save Changes**. Start SE2 using **Launch Space Engineers 2** to load both plugins, and enter a cockpit to see the live feed.

## Import controller bindings from another game

In **Profile Manager**, choose **Import Bindings from another game**. Select **Star Citizen** or **Elite Dangerous**, then choose a saved scheme or browse to its folder. Match each source device to a hardware slot, create the new profile, and open **Imported inputs** for that slot. Use **Detect input** on each physical control before its SE2 assignment appears.

The importer proposes the closest available SE2 controller actions. Keyboard, mouse, and modifier combinations require manual setup.

## Compatibility and feedback

VKB dual sticks and a GNX SEM have been used in-game. Other model and firmware combinations still need testing. Elite Dangerous import has been tested with a sample bindings file. Tobii 6 still needs live-device validation, and native TrackIR input is pending.

If a control behaves differently from its diagram, open an issue with your SE2 Controls and SE2 versions, the exact peripheral model, the switch position or input you tried, and what the app detected. A screenshot of that binding view helps.

This is an independent community project for Space Engineers 2. Space Engineers 2 belongs to Keen Software House. Third-party assets and dependencies remain subject to their respective terms.

## Build on Windows

Install the .NET 10 SDK and the Steam edition of Space Engineers 2. From the GitHub source checkout, use PowerShell to run `Build.ps1`. The script locates the game in Steam. Pass `-Game2Dir` to specify the installed game's `Game2` directory yourself. The game supplies the references required by the controller and MFD plugins.

The public source tree uses placeholder artwork. See the [asset inventory](ASSET-INVENTORY.md) and the [third-party notes](THIRD-PARTY.md) for details. Windows release downloads are published under **Releases**.

## Data use

Profiles and plugin logs are stored under `%APPDATA%\SpaceEngineers2`. Crash reports are written to **Documents > SE2 Controls > Crash Logs**. The MFD plugin writes cockpit readings to a local temporary file, and the optional OpenTrack receiver uses the computer's loopback address. The app reads the binding file you choose when importing another game's controls. Review profiles and logs for personal paths and device details before attaching them to a public issue.

## License

Copyright (c) 2026 KrazyIvan. The original SE2 Controls source is available under the [MIT License](LICENSE). Third-party components retain their own terms and notices.
