# Patch Notes

## 1.4.6 · December 12, 2026 · Binding import shortcut

- Open **Import Star Citizen / Elite Dangerous Bindings** directly from the main window beside **Add Custom Hardware**. The same importer is also available through Profile Manager.
- Select a saved scheme, match its devices to hardware slots, and create a separate profile for the imported bindings.
- The combined plugin remains a separate SE2PL test package.

The changes since v1.2.0 are included below with their original release dates.

### 1.4.5 · December 12, 2026 · Mining cargo, equipment selection, and SE2PL startup

- The Mining MFD now shows ore mass by type on the active grid and a bulk cargo capacity bar above the drill list. The bar includes all cargo occupying bulk capacity.
- Click a selected row again in Grid Equipment to deselect it. Ctrl-click and Shift-click retain their multi-selection behavior.
- The combined SE2PL test plugin starts the installed OCS desktop app when the game initializes. It reuses an open instance and lets the game continue if the desktop app is unavailable.
- The combined test plugin packages controller input and flight telemetry behind one game entry point. The desktop app still provides the MFDs, Control Panel, and profile editor. Existing profiles remain compatible.

### 1.4.4 · December 12, 2026 · GPS search and sector filters

- Search GPS points by name or sector. The panel labels waypoints with their mapped sector when available.
- Select one or more sector checkboxes. All is the default, clears sector selections when clicked, and returns automatically when the last sector is cleared.
- Sector selections are saved by world in the active controller profile and restored when reopening the same save. Older profiles default to All.

### 1.4.3 · December 11, 2026 · Launch through SE2PL

- Added Launch through SE2PL. It saves the active profile and starts SE2 using the loader configured in Steam Launch Options.
- The bundled launch button detects the SE2PL Steam wrapper and directs the user to the SE2PL launch button to avoid loading a second copy of the plugins.

### 1.4.2 · December 11, 2026 · Control Panel grouping

- Added Bulk rename to give multiple selected components the same name.
- Click a selected group again to deselect it. Ctrl-click and Shift-click still support multiple selections.
- Hide Components from Equip List removes a group's members from the equipment list. They stay visible inside the group. The checkbox state is remembered per seat for the app session.

### 1.4.1 · December 11, 2026 · Local test build

- Fixed a Control Panel crash triggered by unreadable block icons and switched category labels to light text.
- Added controller matching when loading a saved profile on another PC. Hardware setup applies the new device IDs while preserving saved bindings.
- Added Eye Tracker Setup download links for Tobii Game Hub and TrackIR. The Game Hub link appears when the Direct Tobii runtime is missing or unusable.
- Eye tracker reset also recenters native Alt-mouse freelook. Third-person zoom distance is preserved.

### 1.4.0 · December 11, 2026 · Expanded Control Panel

- Added category filters, multi-select group editing, and a top-down map that highlights selected equipment.
- Added controls for power, charge mode, doors, lights, wheels, thrusters, connectors, landing gear, timers, and supported grid systems.
- Added LCD surface editing, programmable block script editing and commands, and assignment or clearing of supported toolbar actions.
- Existing profile formats are unchanged. If SE2OCS cannot load a profile, the warning shows the affected file and offers compatibility details.
- Built the app and both plugins against Space Engineers 2 version 4.1.1.97. In-game verification is pending.

### 1.3.0 · December 5, 2026 · Proportional Boost and Control Panel

- Reserve thrusters follow throttle or stick position while Boost is held, reaching full thrust at full input. Only the exact Boost Thrusters group is managed. Its reserves stay off between boosts while the feature is enabled. Disabling Boost returns them to normal game control. Removed Space Brake.
- Added a standalone Control Panel next to Flight MFDs to search the seated grid’s equipment and manage native equipment names and groups. Groups start collapsed and remember expansion per seat for the app session. Input Test and the native bindings reference moved down.
- Added Show All in Game and Hide All in Game for personal GPS points in the current single-player save.

### 1.2.2 · December 5, 2026 · Single-key Windows shortcuts
- The hardware shortcut recorder accepts a single key as well as Ctrl, Shift, or Alt combinations for single and double presses.

### 1.2.1 · December 5, 2026 · GitHub update link
- Added Check GitHub for updates between Donate and About. It opens the project’s GitHub Releases page in your default browser.

## 1.2.0 · December 5, 2026 · Boost, Radio, GPS, and Combat MFDs
- Boost adds a panel for reserve thrusters assigned to the ship group Boost Thrusters. Enable the feature in the panel and bind Boost to a peripheral. Compatible reserves engage at full power in the commanded direction. Optional Space Brake uses centered translation controls and starts off. The same Boost binding still controls the jetpack on foot.
- Combat adds Crosshair, Ship Forward, and Off modes. Adjust the full scan angle from 5° to 45° in 5° steps and bind the mode and angle controls to a peripheral. Weapons and Target Pilots are expandable sections.
- Radio lists receivable broadcasts when the ship antenna is on. Select several frequencies to see bright-blue squares on Radar, or save a broadcast's current position as a native GPS waypoint.
- GPS reads and manages the loaded single-player save's native waypoints. Add from current position or coordinates, rename, move, show, hide, or delete personal markers. Active GPS markers appear as light-gray octagons on Radar.
- Radar has independent Radio and GPS layers. Radio selections are saved per world in the active profile. Top and bottom panel buttons can scroll horizontally when the display is narrow.
- The MFD keeps the last valid frame during brief telemetry interruptions and marks the held data until the feed returns.

## 1.1.9 · December 4, 2026 · Orbit tuning, Input Test, and MFD updates

- Fixed missing diagonals in Whole Hat Third-Person Orbit for eight-way POV inputs, including VKB controls that Windows reports as a POV. Existing mappings use the fix automatically.
- Added per-hat Orbit Settings. Choose automatic POV diagonals, learned directions only, or two analog axes. Adjust orbit speed, reverse either direction, and set an analog dead zone.
- Added Input Test beside Flight MFDs, with “Toggle to test” inside the button. The toggle and matching control labels turn red as you test detected buttons, hats, and axes.
- Moved SE2 Native Bindings Reference below the Flight MFDs and Input Test buttons and added an isometric ship icon to Launch.
- Added prominent Hardware setup instructions for linking each device with Identify before assigning bindings.

- Place each MFD’s page buttons at the top, bottom, left, right, or on both sides. Changes apply immediately and save with the seat layout.
- Choose the standard outline or one of five optional recessed bezels. Retro Terminal doubles the frame depth for a rounded, olive CRT-style housing. Flight Deck, Industrial, Avionics, and Explorer have distinct hardware accents.
- Moved the grid name, MFD number, and connection status onto one row. Long grid names narrow to half their normal width before the remaining text is clipped.
- MFD layouts are saved separately for each cockpit or seat, including open displays, page, geometry, filters, and expanded rows.
- Added grid antenna counts, suit antenna state where available, and live dampener mode to Systems.
- Added Targeted Grid to Combat and target override to Radar. In-range locked targets ignore the contact visibility filters and use yellow or bright pink. Grids with an observed seated player use purple when unlocked.
- Added Connected Grids for direct locked connectors, with bulk cargo, grid details and verified resource direction where available.
- Added Radar contact color controls, a jagged ore symbol, 100 m and 250 m zoom presets, sector and planet information, and a 90 m Large cutoff.
- Displayed target speeds follow the SE2 HUD speed setting. Other measurements use their game preference where exposed, with metric defaults.

- Cargo now filters expandable item inventories by type and puts bulk cargo containers first, largest capacity first. The capacity bar counts bulk cargo and eligible transfer inventories, with personal storage and weapons excluded from its totals.
- Systems adds gravity, mass, braking-distance and lift estimates, time-to-empty estimates, and expandable landing gear, connector, rotor, hinge, and piston status.
- Damage silhouettes use a higher-resolution raster. Combat shows per-weapon ammunition and firing state. Mining shows per-drill status and observed collection.
- Radar adds relationship-specific contact labels, estimated sizes, static/mobile tags, and estimated terrain elevation where the game can provide it.
- Added an Add Custom Hardware wizard. Create a layout from a Windows controller, rename inputs, place callouts on an optional photo, and share layouts as .se2device files.

## 1.0.9 · December 4, 2026 · MFD visibility

- Added a Show All MFDs / Hide All MFDs button in Flight MFD Setup. Each display keeps its own page, window layout, and radar settings.

## 1.0.8 · December 4, 2026 · Keyboard shortcuts, radar filters, and VIRPIL throttles

- Detected hardware buttons and POV directions can send a key or Ctrl, Shift, and Alt combination. Record or clear separate single- and double-press shortcuts and save them in the active profile. The editor flags overlaps with SE2 and MFD bindings.
- Each MFD can independently hide friendly, neutral, hostile, and ore radar contacts. Its visibility selection is saved with the profile.
- Added VIRPIL MongoosT-50CM3, MongoosT-50CM4, and CDT-VMAX throttle visual layouts. Replaced the CM2 diagram art with official product images and repositioned its input callouts.

## 1.0.7 · December 4, 2026 · Radar contacts and MFD setup

- Ore detector deposits appear as burnt-orange rings. Friendly, neutral, and hostile grids retain green, white, and red triangles. Radar counts grids and ore separately.
- Moved the larger Flight MFDs button below the Operator's Manual button.
- Made the visibility and Always on top labels white in Flight MFD Setup.

## 1.0.6 · December 4, 2026 · Flight MFDs and VIRPIL throttle

- Added four independent floating flight displays with Damage, Cargo, Systems, and a tilted Radar. Each window can show any page at any time, including the same page as another window.
- Each profile remembers open MFDs, selected pages, window position and size, opacity, Always on top, and radar range.
- Added keyboard shortcuts and controller button combinations for each MFD. The binding editor flags overlaps with flight controls and other MFD commands.
- Launch Space Engineers 2 now asks Steam to start the game with the controller and telemetry plugins together. The Flight MFDs button opens the display setup during or before flight.
- Added visual bindings for the VIRPIL VPC MongoosT-50CM2 throttle.

## 1.0.5 · December 3, 2026 · Axis assignment fix and crash logs

- Fixed a crash when assigning an axis before the profile had been saved.
- Added local crash reports under Documents → SE2 Controls → Crash Logs.

## 1.0.4 · December 3, 2026 · Import game bindings

- Profile Manager can import Star Citizen XML exports and Elite Dangerous .binds files into a new SE2 Controls profile. Choose a saved scheme from the game's default folder or browse to another folder.
- Review the proposed controller actions and assign each source device to a hardware slot. Identify your physical hardware, then detect the imported controls individually before their game assignments are applied.

## 1.0.3 · December 3, 2026 · Desktop shortcut

- Added a button under App Settings to add or remove the SE2 Controls desktop shortcut. Changes take effect immediately.
- Added a checked-by-default Create Desktop Icon option in Setup and an Uninstall shortcut in Start. Uninstall also remains available in Windows Installed Apps and preserves profiles and backups.

## 1.0.2 · December 3, 2026 · VIRPIL panel photos and app icon

- Replaced the generic schematic for each VIRPIL Control Panel #1, #2, and #3 with its own product photo. Positioned the existing binding callouts using VIRPIL's control maps and added the two Panel #1 analog dials.
- Added a custom SE2 control-station icon to the application, installer, Start menu shortcut, and taskbar.

## 1.0.1 · December 3, 2026 · Switch positions and detents

- Added separate GNX SEM bindings for both three-action rockers, all four mode positions, all three landing-gear positions, and four flap detents. Added analog callouts for the configurable gear and flap axes. Preserved existing learned controls.
- Added the STECS STEM landing-gear center position. Clarified VIRPIL Panel #2 switch groups and exposed firmware-mapped center positions for the documented three-position switches on Panels #1 and #3 and the VMAX Prime.
- Added missing Logitech X56 controls and corrected the X52 and X52 Pro throttle hats to eight directions.

## 1.0.0 · December 3, 2026 · Windows release

- Adds a per-user Windows installer, Start menu shortcut, and in-place updates. Setup can back up existing profiles to Documents or a folder you choose. The installer bundles the .NET desktop runtime, SE2 plugin, and Operator's Manual.
- Supports analog controls and buttons for sticks, throttles, pedals, wheels, panels and gamepads. Includes clickable hardware photos or schematics, the Windows Inputs detector, and a full keyboard layout.
- Searches the installed SE2 action catalog and shows the game's keyboard and mouse bindings by section. Supports axis reversal, response curves, dead zones, individual hat directions and center presses, whole-hat camera orbit, and third-person zoom.
- Supports separate single-press and double-press actions, clearing assignments, and detecting controls again. Saved profiles include hardware and tracking settings. Use Profile Manager to rename, back up, or delete profiles and restore the last-used profile at startup.
- Opens Eye Tracker Setup with the direct Tobii source by default where available and retains the OpenTrack UDP option. Includes a feed test, linked and independent dead zones, enable and recenter bindings, and ship, vehicle, and on-foot settings. Tobii 6 needs live validation. Native TrackIR input is pending.
- Adds Launch Space Engineers 2, app text scaling, Steam shortcut management, About, and a linked Operator's Manual.
- Updates SOL-R grip and base photos and includes diagrams for VKB SCG Standard and Premium variants, STECS, VIRPIL, Thrustmaster, Logitech/Saitek, MOZA, and gamepad layouts. Device and firmware combinations still need live testing.
