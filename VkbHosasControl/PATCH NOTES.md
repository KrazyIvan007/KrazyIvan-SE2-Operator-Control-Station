# Patch Notes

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
