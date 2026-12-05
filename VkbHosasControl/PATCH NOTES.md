# Patch Notes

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
