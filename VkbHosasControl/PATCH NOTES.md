# Patch Notes

## 1.6.40

Changes since v1.6.19

### New Features and Major Updates

- **Building Tools & Help.** Building Tools now sits above MFD Setup. Block Sampler copies the type, size, color and orientation of an unlocked block. Double press requires two taps within 320 ms. Auto-Deposit moves selected item categories at an inventory port. Build Planner queues blocks, tracks missing parts and supports partial pickups and repeat batches. These tools are experimental in Single Player and Multiplayer Play Test. SE2 controls inventory access.
- **Grid Production Manager.** Select Smelters, Assemblers, Refineries, Fabricators and Gearforges by type. Check machines for automation. Use Ctrl or Shift to select rows and apply machine quotas independently of grid targets. Both compare against shared stock. Progression limits automation to unlocked machines and the parts and ingredients needed by unlocked blocks. Creative lists all supported machine recipes. Use Add another LCD to stream Auto Production to multiple screens. Each item has its own row with a priority key, aligned columns for five-digit quantities and guide lines for long lists. Every page repeats the legend. OCS counts cargo, machine outputs and queued work, including selected container targets when sorting is on. Enabled production and Grid LCD streams continue without a pilot and resume on load. Choose Save and Start once for older plans. Pause preserves queued work. Stop Stream restores the previous display. Experimental in Single Player and for Multiplayer Play Test hosts.
- **O₂/H₂ Management.** Check generator power and tank levels for each gas. Switching selected generators affects both gases. Use Add another LCD in gas and power management to stream to multiple screens.
- **Power Management.** Compare generation by source, demand, battery discharge and spare capacity. Mixed settings change only when edited. Switch selected blocks on or off and choose Charge, Auto or Discharge for batteries. Power and gas include mechanical subgrids. Production keeps separate plans per grid. All three managers exclude grids linked only by connectors. Use Single Player or the Play Test host.
- **Autopilot.** Experimental close approaches search around obstacles and through hangars and tunnels. Each new obstruction or reroute gets up to three minutes. Repeated scans of the same blockage share that time. OCS checks hull clearance before turning or moving sideways and may stop short of a blocked GPS marker. Within 1 km of arrival, OCS waits up to 25 seconds for an unrelated ship blocking the path. Farther out it tries a detour. The 10 km hostile exclusion still applies.
- **Desktop and Keybindings.** The smaller SE2PL button sits below direct launch. Review Bindings checks OCS and native shortcuts, including building tools. Multiplayer Play Test targets 4.2.0.1570. Home groups tools in one left menu. App Settings has shortcuts to each section. In OCS Keybindings, start with an action or a control, search by name or assigned input and review conflicts before saving. Larger control labels stay readable as the device photo resizes. Switch between hardware views, including Base where available, or expand the diagram for a closer look.
- **Command Panel.** Bridge combines an interactive 3D ship, damage markers, flight readings, equipment switches, resources and route progress. Add 3D ship to any design or customize a copy of Bridge. Standard and custom screens share the new tabs and instrument styling. In Command Panel Customizer, combine up to four instruments offline, including Landing View, Landing Assist or a Button Panel with up to 24 buttons and 243 searchable icons. Share designs across profiles and set tab order, menu edge, Always on top and automatic on-foot switching per profile. Game commands require the matching plugin. Touch and Multiplayer Play Test support are experimental. Thruster and landing gear commands require the host in Play Test.
- **Toolbar.** Open the standard Command Panel tab to switch rows, search the icon library and hold + to choose variants. On foot, use a tool directly or drag it onto a numbered slot. Undo restores the last confirmed drop if the slot still matches. In a seat, Grid actions shows your assigned shortcuts. Toolbar States opens the Customizer for named templates shared across profiles. In-game changes update an unsaved copy. Toolbar support is experimental in Single Player and Multiplayer Play Test, including guests.
- **WINWING hardware.** Select your base, grips, options or panels in Hardware Setup. Read the controls Windows exposes for each device, including split devices. Check each switch in Input Test. Compatible force feedback devices have a manual test. Hardware coverage is experimental.
- **Docking Manager.** Auto-dock near GPS only considers enabled, accessible ports within 500 m. Saved pairs take priority, then distance. If no suitable berth is found, the ship stops. Enabled ports appear as destinations even without a saved pair. Single Player allows walking during GPS cruise. Return to the original seat for docking. Multiplayer Play Test hosts can use shared ports on non-hostile player grids when SE2 permits access.
- **Ship controls.** Bind thrusters to a toggle or separate On and Off commands. Lock or unlock landing gear and toggle AutoLock independently. Use keyboard, controller or Command Panel buttons on the occupied grid in Single Player or as the Multiplayer Play Test host.
- **Flight MFDs.** The displays share the Command Panel’s tabs and instrument styling. Wide Autopilot windows put flight status beside route controls. Systems shows resource cards. Choose Borderless, Edge, Bridge or Vector for each flight display and FPS Radar. Existing bezel choices map automatically. Cargo opens with item totals across all reported inventories. Collapse Ship Totals to browse containers. Filters only affect the container list.
- **FPS Radar.** Zoom in to distinguish equipment such as refineries, assemblers, batteries and tanks. Colored sockets identify ports on conveyor equipment even when the surrounding grid fades. Both the standalone display and Command Panel use shapes from SE2 where available and schematic models when the game supplies only a box.

### Minor Updates and Refinements

- **Hardware Setup.** Each profile starts with six cockpit panel slots. Choose Add Panel for more, then Identify each device. Use Remove on an extra slot and Undo if you change your mind. Save hardware setup clears the removed slot and its bindings. Other panels keep their numbers and assignments.
- **Window help.** Open About in Player Management, Grid Management and other setup windows for a short guide to the current task.
- **Command Panel.** Engineering shows the Damage MFD’s paired ship views. Enlarge the 3D, top or side view to inspect individual blocks. The Customizer uses a 3D sample ship. Add or remove instruments, drag dividers to resize neighboring panels or double-click to balance them. Use the barred arrows in Options to move a tab first or last. Slimmer side menus and a full-height live view leave more room for readings. The yellow Waiting for SE2 message clears at launch. Topo Radar follows the first enabled Topo MFD’s automatic or manual Docking View setting. Choose Set Default View on an MFD or Command Panel to save the angle, pan and zoom. Topo Radar applies the default to new grids. Docking View remembers the seat separately for each MFD and for Command Panel.
- **Telemetry.** Switching tabs or minimizing Command Panel releases unused feeds. Other MFDs, cockpit LCDs and active flight systems keep the data they need. The Customizer runs on sample data. Ship speed can update without a full radar scan.

### Bug Fixes

- **Grid Cargo Manager.** A container with a stocking target can now draw from another container with the same item or category rule while preserving the source’s reserve. Long scans resume where they paused so items near the end of the list can move. The selector shows the container name and conveyor connection, and the status line explains why transfers may be blocked. Sorting works in Single Player and is experimental for Multiplayer Play Test hosts.
- **FPS Radar.** The MFD and Command Panel now track player movement separately from grid scans, targeting the selected rate up to 60 Hz. Home shows motion and scan rates separately. Radar now draws rover wheels. Heavy scenes use less detail during movement and restore it at rest. To reduce stutter near dense grids, large scans update at up to 10 or 15 Hz and use less temporary memory. Smaller scans return to the configured rate. Show FPS MFD now switches to Hide FPS MFD in MFD Home and Player Management.
- **Sloped windows.** FPS Radar and Topo Radar prioritize measured glass surfaces and reuse them across refreshes. The small Topo ship marker follows sloping faces more closely. Damage and Bridge use angled window surfaces when SE2 supplies them.
- **Grid settings.** Converting to Ship or Station automatically saves that choice for this grid and world. Remember type is only shown when the current type differs from the saved setting or has never been saved. If a different save ID hides your docking route, review a matching pair in Docking Manager and save it in that world.
- **Autopilot.** Home follows the player and profile across reloads of the same save. Canceling Take Me Home clears a pending request. Docking retries blocked approaches, distinguishes the parked receiver from other traffic and corrects small centering errors. A lock still requires SE2 confirmation.
- **Command Panel.** Reduced delays when clicking or dragging OCS windows while Command Panel and separate MFDs show radar together. The live panel waits for telemetry on startup, the layout selector hides internal identifiers and the selected tab stays in view when you resize the panel. The Toolbar waiting message stays steady while SE2 prepares the seated toolbar.
- **Telemetry.** A delayed hull scan no longer clears the other instruments. The Damage view briefly labels the last complete scan from the same seat while it waits for fresh readings.

## 1.6.19

Changes since v1.6.0

### New Features and Major Updates

- **In-app updates.** Update OCS directly from the Home screen. No need to visit GitHub or download the installer yourself. Click OCS Update Available to compare versions. Save your work, exit SE2 and select Update OCS. OCS downloads and verifies the installer, then closes and opens Windows Setup. Follow the prompts to finish. The button pulses while an update is available and SE2 is closed, even if Home animations are off.
- **Autopilot.** OCS checks hull clearance and braking room around asteroids, terrain and crossing grids. It looks for a clear departure beside a station and rejoins the GPS route after a detour. Beyond 10 km, ships can pass checkpoints at cruise speed when safe. OCS aims to stay 10 km from hostiles and searches for an alternate hover point if needed. Single Player and Play Test hosts can coast in clear space and use gravity on straight descents. On steady seated GPS descents, OCS checks braking thrust in the current orientation. Face direction of travel keeps the cockpit pointed along the route. OCS can turn to use the strongest thrusters when rapid braking is needed and the turn is safe. Flight guidance remains experimental. Play Test guests can try seated GPS flight and Escape Gravity with dampeners on and sufficient ship data. Hosts and guests can use Faction rendezvous to approach a visible teammate and stop short. Losing contact triggers braking.
- **Docking Manager.** Autopilot & Dock is experimental in Single Player and for Multiplayer Play Test hosts. Enable the receiving port, keep the receiver parked and use Set Docking Position while locked to save the angle. In multiplayer the host must own both grids. Engage Autopilot, Take Me Home and Autopilot & Dock to another port can now enable thrusters and dampeners, verify a clear exit and unlock one connector automatically. Stay seated through departure and docking. Sensors work with MFDs hidden. Guests can use Landing Assist for manual docking.
- **Grid Project Manager and Blueprint/Layout Editor.** Estimate materials, ore and power. Resize rooms, move walls and equipment, edit floor and roof tiles, or add an airlock, glass roof and raised supports. Check conveyors and the 1.5 m walking route. Quantity changes preserve layouts. New equipment waits beside the plan. Copy to SE2 skips items outside or crossing walls. Reserve space for recovered equipment without adding it to costs or placement. Undo 20 layout edits with Ctrl+Z, recall the last 10 layouts or use Save As. Planning works offline. Copy to SE2 requires the matching Single Player plugin and remains experimental.
- **Grid Management.** Convert the seated grid between Ship and Station while keeping attached grids docked and unchanged. OCS remembers the choice for this save and checks that it is safe before restoring it. Available in Single Player and experimentally for Multiplayer Play Test hosts. Guests see a disabled conversion control (Coming Soon). Cargo rules also support Play Test hosts experimentally.
- **OCS-LCDs.** Pick blocks or groups and show totals, individual readings or both. Working identifies each block by name. Add bars, alerts, quotas and mirrored text. Play Test hosts can try live text on their own panels (experimental), alongside Single Player support. Styled snapshots require Single Player.
- **Player Management.** Save multiple named Toolbar States, preview each page and load them across saves on the same PC. OCS backs up your personal toolbar first and leaves cockpit controls alone. Toolbar States are experimental in Multiplayer Play Test. Track suit reserves, ammo, gravity, speed and play time in Live Status. Keep notes live on an LCD after leaving the grid. Link Personal Notes in Single Player or, experimentally, as a Play Test host on your own grid. Hosts can also link confirmed Faction Notes. The linking PC shows formatted pages with your fonts, colors, sizes and paragraph styles. Other players see native LCD text. Treat linked notes as public.
- **Audio Panel and crew alerts.** Assign sound blocks to flight events including Docking Complete in Single Player and experimentally as a Play Test host. Single Player adds 40 recordings and local clip imports. Block default falls back to Crew · Male when an assigned block has no sound. Hostile contacts have their own warning. Alerts play in sequence with at least 20 seconds between detour and return calls.
- **FPS Radar.** Spot damaged or unfinished blocks by their light-yellow blink in Single Player and experimentally in Multiplayer Play Test. Projected plans stay hidden. Change the alert color or turn off Show damaged blocks in FPS Radar Options. See translucent machinery and trace bends, tees, crosses, junctions, adapters, wall inserts and sorters. Fade decks and walls with Grid transparency to see embedded conveyors. The slider saves automatically per profile. Disconnected lines pulse red. Experimental Play Test markers track nearby faction members by name and distance. Choose from the same five cockpit bezels as the flight MFDs. Each grid can show 8,192 blocks within 10 m and another 8,192 farther out.
- **Custom Keybind Wizard.** Detect a key, button or hat direction and choose a single, double or long press. Bind one action or save a named sequence with delays, review conflicts and reuse it from the profile. Map either direction of an SE2 analog action to buttons, including Toolbar Left (+1) and Toolbar Right (-1). Multiplayer Play Test support is experimental.
- **Radar and 3D maps.** Left-drag to rotate, right-drag to pan and scroll to zoom without changing detection range. Topo adds a scaled ship and gravity in g. Double-click an asteroid for Detail Scan. Use Previous and Next to cycle through scans. A cyan ring and scan number identify the selected rock on Topo Radar. Choose Solid, Contour, Wireframe or Heatmap. With Show Ore Hotspots on, Heatmap shades the rock from green through yellow to red as local ore estimates rise. Play Test shows detector contact clusters only. Radar, Topo with Docking View and Landing Assist support cockpit LCDs at up to 24 fps in Single Player and experimentally for the OCS pilot in Play Test.
- **Azeron keypads.** In Hardware Setup, choose Keypad → Azeron for Cyborg I or II. Diagrams cover the 29 or 30 inputs, including the five-way switch and thumbstick click. Detect both axes or use directional inputs.
- **Engineer selection.** Choose from six characters on Home, including Androids and three-eyed Aliens in emerald or dark crimson and black. FPS Radar characters walk as you move, hover with the jetpack on and show exhaust during thrust.

### Minor Updates and Refinements

- **Autopilot.** Use Engage Autopilot and adjust Maximum Autopilot Speed directly on the MFD. CANCEL AUTOPILOT brakes first. Take Control returns control immediately when seated. In Single Player, set pilot separation from the nearest ship block (default 200 m).
- **Desktop and profiles.** Use Save Profile As in Profile Manager to make a new active profile from your current settings. Windows remember their size and position, including Patch Notes per profile. One OCS instance runs per session. Coming Soon tabs appear last. The Discord invite is beside Donate on Home.
- **Stream rates.** How rates are calculated explains how CPU, RAM and graphics compare with Keen’s requirements and which component limits the suggested rate.
- **Hardware Setup and shortcuts.** Find Add Custom Hardware in Hardware Setup. Search OCS Keybindings for MFD actions. Changes also appear in MFD Bindings. Bind analog hats as full axes or individual directions and assign the center click separately.
- **Speed limiter.** Toggle the cockpit speed limiter from a keybind. Systems and Radar show its current state. The autopilot speed setting stays independent. Multiplayer Play Test support is experimental.
- **Sound blocks.** The Audio Panel asks before replacing an SE2 playlist. Unassign restores it unless you selected new sounds in SE2.
- **Cargo MFD.** Play Test guests can try read-only inventory lists while seated. Totals cover only the inventories SE2 shares.

### Bug Fixes

- **Autopilot and docking.** Fuel estimates exclude lift in zero gravity. OCS waits for connector movement to settle before lifting and can follow a verified path through the last waypoint without stopping. OCS waits for stable flight before increasing the speed target on descent and avoids a burst of acceleration after a late turn toward the hover point. OCS allows for small speed differences at cruise, checks the ship’s actual direction during a turn and can brake to replan a blocked grid pass. Brief sensor delays are retried. Connector pairs, taught angles and Landing Assist options persist separately from MFD layouts. Docking Complete waits for both ports to confirm lock.
- **Crew alerts.** Block and voice changes save immediately per grid and profile. Editing one event keeps other rows intact. A damaged entry no longer resets alerts on other ships.
- **Multiplayer Play Test.** The plugin uses the game’s matching JSON libraries. Shared profiles keep Single Player clips while host alerts use native sounds. The option to leave the seat stays disabled in Play Test.
- **Toolbar States.** Loading a personal toolbar now requests native icons for tools and blocks, including unchanged slots with blank icons.
- **Radar.** Overlapping FPS scans reduce gaps in decks. FPS Radar now reads physical ports even when a conveyor has no network node. Docking View retains the last complete grid as new data loads.
- **MFD mouse input.** Flight MFDs and FPS Radar ignore mouse input while SE2 has focus. Alt-Tab to OCS to click, drag or scroll.
- **Custom hardware.** Invalid or oversized layouts show an error without discarding edits.
- **Imported bindings.** Star Citizen and Elite Dangerous imports match controls detected before or after import. Use Match detected inputs to repair blank assignments in older imports.

## 1.6.0

Changes since v1.5.10

### Highlights

- **Live radar on cockpit LCDs.** Stream Radar, Topo Radar with Docking View, or Landing Assist to an in-game screen at up to 24 fps in Single Player. **Multiplayer Play Test cockpit feeds (experimental)** appear only on the OCS pilot’s occupied seat, locally on that PC. Identify screens by name and number. The feed stays live when you switch pages or hide MFDs.
- **Faster, clearer radar.** Set all five telemetry targets together from 5–60 Hz (default 20 Hz) or tune them individually. Preview hardware recommendations and compare actual rates on Home. Smoother terrain, continuous decks and distinct colors make stations and mobile grids easier to tell apart.
- **GPS Autopilot (experimental).** Check fuel, power, gravity and lift before departure. Plan around planets and gravity wells, follow the route and level out when thrust allows. Assign crew alerts or walk aboard in Single Player with separation braking. **Take Me Home (experimental)** starts a checked flight to your saved Home in one click. Escape Gravity works independently of GPS.
- **Redesigned OCS.** Home puts your profile, controllers, plugins and live telemetry in one place. Browse tools from side menus in Grid Management, Player Management and MFD Setup. Each profile remembers its engineer, starfield and music settings.
- **Image-to-LCD.** Import or drop a PNG or JPEG, crop and scale it for the selected screen, then apply it in full color without the Mod SDK. Keep a library and load history per profile.
- **Video-to-LCD.** Preview and loop up to four seconds at 24 fps. An optional sound block plays its own start cue. The video soundtrack plays in the desktop preview. Images and videos stay on the local Single Player PC.
- **OCS-LCDs.** Drag readings into display order, add bars and warning thresholds, and save reusable Logic Setups. Apply live native text or a styled snapshot with individual fonts and colors.
- **FPS Radar.** Scan 10–100 m around the engineer on foot. Follow conveyor bends, spot isolated lines, find cargo access points and see the direction of incoming fire.
- **Asteroid scans.** Orbit a rock in Solid, Contour or Wireframe. Select **Show Ore Hotspots** in Inspect Scan to see green detector contacts and experimental amber hints in Single Player. Name a GPS marker on the sampled surface in Single Player or copy the coordinates in the Multiplayer Play Test.
- **Topo Radar and docking.** Save a terrain view per grid and set a default for new grids. Read pitch, bank, altitude and speed in gravity. Docking View hides the horizon and tracks both connectors, including on moving ships.
- **Native SE2 keybind editor.** Search by familiar terms like Run or Dock, edit either keyboard or mouse slot, reset defaults and spot conflicts between actions available at the same time. Save directly with SE2 closed or apply live when the plugin is available.
- **Player Management.** Manage GPS points here, even on foot. Review session history, exploration and death locations. Keep formatted Personal Notes for each save, edit them offline and exchange RTF files. The Multiplayer Play Test adds experimental faction notebooks and a notes inbox.
- **One installer for both launch options.** Install SE2OCS once. Choose Launch SE2 Directly or Launch through SE2PL on Home with the same profile. Setup includes direct-launch plugins. The optional SE2 Plugin Loader manages its own plugins.

### Updates and refinements

- Standard Radar shows ship speed in m/s. Topo Radar remembers separate ranges for space and gravity per profile, including a 100 m close-up in space.
- Inspect Scan remembers its window and style. When your rock leaves range, a 15-second countdown gives you time to return before OCS selects the nearest rock or clears the view.
- Try Autopilot in a separate save. Bind Cancel Autopilot, check the route and take over to land or dock. OCS aims for 10 km clearance from detected hostiles. Late detection can reduce that margin.
- Select Set as Home in Player Management → GPS or Autopilot to save one marker per profile and world. Autopilot lists active markers only. Take Me Home can reveal a hidden Home and shows a red explanation if flight is refused.
- GPS Flight and Take Me Home slow for arrival at any cruise setting. OCS aims for 250 m above ground or about 250 m from the hull at a verified asteroid destination. It rechecks the route around passing asteroids with a 2 km clearance target. Station clearance is unchanged.
- Escape Gravity continues past the gravity boundary before braking. In gravity, steady cruise preserves lift while reducing opposing thrust. STOP FLIGHT brakes and Cancel Autopilot returns control to a seated pilot.
- Hold for ship Boost responds immediately while reserves are ready. Reuse single, double and long presses on foot. OCS warns before a seated action conflicts with Boost and keeps your original binding if you cancel. Existing Boost bindings retain jetpack boost.
- Assign Primary and Alternate MFD shortcuts from each setup page. Use single, double or long presses (0.6 seconds) on digital controls. Toggle individual displays, the seated set or FPS Radar without losing the layout.
- Drag a vertical MFD button divider to resize it or double-click to fit. Widths save per profile, grid and display. MFD Home can save seat defaults and lock individual layouts.
- Move or replace a cockpit feed without a confirmation dialog. Leaving the seat restores the previous display. Returning to the seat resumes the saved feed. Unused telemetry streams pause.
- Landing Assist saves a 1–100% maneuvering thrust limit (default 5%) per grid and profile. Auto and manual Docking View share a 20 m–5 km range, hull transparency and a saved camera per seat.
- FPS Radar shows the engineer walking only when you move on foot. Customize the steel blue and teal grid colors. Topo Radar shows 20 m contours on planets and 3 m contours on asteroids and in Docking View.
- Grid Management includes hinge, rotor and piston subgrids in Control Panel, Cargo Manager and Power Management. Zoom and pan the ship map. Remote access remains disabled.
- Head tracking continues when another window has focus. The toggle remembers its state after a restart. App Settings can keep SE2 audio playing while you use OCS.
- Plugin Manager keeps separate direct-launch selections for Single Player and Multiplayer Play Test. Setup supports Play Test build 4.2.0.1565.
- Hardware Setup adds force-feedback and vibration diagnostics. Bind grid power to toggle, on or off. Radar can display ore names.
- Added the KIV Logics Patreon page. Choose Donate to Development on Home or visit https://www.patreon.com/cw/KIVLogics

### Bug fixes

- Radar skips contacts with unavailable positions. Interrupted telemetry readers retry independently so one missing contact need no longer shut down the MFD feed.
- Clean Install now keeps your choice to hear SE2 when you Alt-Tab to OCS.
- Fixed a shared Boost control waiting for the double-press window or firing a long press instead of sustaining reserve thrust.
- Fixed recurring speed dips during steady flight in gravity. Autopilot excludes your ship and pilot from clearance checks, reads cancellation shortcuts directly in SE2 and retries status updates after a file lock.
- Reduced flashing on Landing Assist and cockpit LCDs during movement and game refreshes. Topo Radar can send a fresh frame through a second file when Windows locks the first.
- Fixed a black LCD after reloading a saved local image. Moving a graphical feed restores its former screen without disturbing other assignments.
- Fixed an FPS Radar startup crash and reduced gaps when zooming out. Scans retain up to 4,096 blocks per grid within 10 m and 4,096 farther out.
- FPS Radar fades foreground rock near the engineer and hides terrain behind floors and walls. GPS and ore markers follow movement more closely.
- Reduced lag near connectors and improved port tracking at the edge of Docking View.
- Restored cockpit display positions after leaving a seat and FPS Radar placement and visibility after a restart.
- SE2 Keybinds no longer flags actions exclusive to on-foot and flight controls as conflicting. If live changes cannot be applied, OCS queues them until SE2 closes.

## 1.5.10

- One OCS app offers direct SE2 launch and launch through SE2PL from Home. Standalone Setup installs the required game plugins automatically. SE2PL Setup installs the desktop app, and SE2PL manages the game plugins.

- Renamed Ground Radar to Topo Radar and added a 500 m detection setting. Saved page selections carry forward.
- Topo Radar overlays static grids and directly docked ships in pale green. Static-grid connectors pulse green within 500 m of the grid.
- Topo Radar automatically switches to a 3D Docking View when Landing Assist detects a connector in range. It shows ship and station block geometry, highlights the docking connectors, and adjusts the zoom to keep the player ship in frame. Brief telemetry gaps and small distance changes near the range limit do not switch the view back and forth.
- Topo Radar draws your ship at its flight elevation so it appears at the correct height relative to station connectors.
- Topo Radar uses occupied block bounds for a more recognizable station and docked-ship silhouette when detailed geometry is available.

## 1.5.1

- **Download and install the OCS desktop app from GitHub.** Enable SE2 Operator Control Station in SE2 Plugin Loader and launch the game there. SE2PL installs and updates the plugin. Select regular SE2 or the separately installed Multiplayer Playtest to use the matching plugin build.
- The Home dashboard opens SE2 Plugin Loader directly.

## 1.5.0

### Highlighted fixes

- **Recurring gameplay stutter fixed.** Controller discovery now runs off the game thread. A Windows 10 tester confirmed that this resolved the recurring stutter reproduced on v1.4.30.
- **Flight MFD telemetry now keeps working in zero gravity.** OCS continues sending ship data when SE2 provides no gravity probe reading. Gravity and altitude show as unavailable until readings are available.

### Other changes

- Log which telemetry operations take the most time during a slow update.
- Ground Radar shows denser nearby terrain, widens coverage at higher detection settings, and checks for smaller possible cave or tunnel openings near the ship.

- Review Bindings lists actions assigned to multiple inputs in the current OCS profile, including the controller or keyboard input and press type.
- Open the latest game log folder from App Settings and open the saved profile or configured backup folder from Profile Manager.

- Setup offers an optional Clean Install that replaces the app, sets aside its workspace and telemetry cache, and retains saved profiles and active bindings.
- Plugin logs record the Windows build and registered display-driver versions.
- Stream to Cockpit explains unavailable telemetry, unsupported sessions, and missing LCDs instead of leaving an inactive picker.

- Record slow MFD telemetry passes and controller enumeration separately to diagnose periodic game stutter.
- Pause page-specific MFD telemetry when no visible MFD or active cockpit display needs it. Grid Management and background tracking continue to receive their data.
- Ground Radar uses elevation contours, a subdued heatmap, and a high-contrast ship marker to make terrain relief easier to read.
- Ground Radar adds a saved 1–10 km detection range, smooth camera motion, and a crossfade to the no-topography warning.
- Ground Radar flags possible cave or tunnel entrances when terrain probes find a clear path with rock above and below.

- Retry briefly when Windows blocks a telemetry file replacement and log details if the write still fails.
- Ground Radar previews a 3D elevation heatmap within 1 km of planetary terrain, with ground contacts from Radar. Sampling pauses when the page is closed.

- Stream to Cockpit sends text readouts to an in-game LCD in single-player. Assign Next or Previous Cockpit Page to cycle its feed. Seat assignments resume after reloading the save.
- Long cockpit LCD readouts scroll automatically and independently on each screen.
- Fixed hardware photo loading and preserved access to input bindings when a photo is unavailable.
- Grid Management adds native sorter item filters and turret target categories, plus resource storage and wind turbine readouts.

- Power Management shows whole-grid electrical generation, battery discharge, demand, power served, and spare capacity.

- Manage native GPS groups, move or ungroup markers, and show or hide group markers together. Matching groups retain related markers labeled **Outside of Filter**.
- GPS Info shows the sector, known creation date, last recorded visit within 5 km, and whether OCS confirmed a share.

- **Send to Players** shares eligible GPS points through SE2’s native faction GPS list during the Multiplayer Play Test.

- OCS checks GitHub for updates at startup and highlights the release link when a newer version is available.

- Player Management records save activity and shows the native world type and current mission status when available.
- Power Management shows battery and gas storage, flow and time-to-empty estimates, and docked grid ownership and transfers.

### Home and Keybindings

- One OCS installer launches regular SE2 or Steam Multiplayer Play Test with the matching plugin and shared profiles.

- Added a Home dashboard for launch, grid management, MFD setup, hardware, and head tracking. Keybindings has a dedicated screen with profiles, imports, and Save Changes.
- The Operator’s Manual includes the new Home screen and the project roadmap.

### Landing Assist

- Added a docking MFD with a perspective view of the target connector, separation distance, and pitch, yaw, and roll cues in the pilot seat's flight axes.
- The optional yellow **[LOCKABLE]** cue uses SE2's parking and connector state. Precise alignment merges the crosshairs in green with **Ready to Lock**.
- Save a 10–100 m detection range, optional **Parking Connector** name filter, colors, and stream rate per grid.
- Added a bindable Landing Thrust Limit Assist switch. It applies to maneuvering thrust near eligible connectors. The default is 5%, adjustable from 1–100%. Automatic gravity support and Boost Thrusters retain their normal behavior.

### Grid Management

- Added timed warhead controls. Grid Management explains when it cannot access the server simulation in a joined playtest session.

- Control Panel adds direct control velocity, motor response, and damping for pistons, hinges, and rotors, plus both piston recovery velocity settings.
- Fixed projectile weapons with a native shooting toggle now offer continuous shooting in the Control Panel.
- Control Panel adds LCD font size, padding, and image interval, sound block loop delay, and projectile weapon reload.
- Control Panel adds Off, Mine, and Dig for drills and a Tool active toggle for welders and grinders.

- Added Grid Cargo Manager for current and connected grids. Assign containers by category or item, rename containers, and enable or disable sorting per grid. The game plugin saves rules with the world and can sort while the seat is empty or the OCS desktop app is closed.
- Sorting uses dedicated cargo containers as sources and destinations. Connectors can carry items, while reactor fuel, gas tanks, and cockpit inventories are excluded from OCS sorting.
- Cargo discovery can resume on the next update when a large connected grid exceeds the scan budget.
- **All** accepts overflow as normal storage. **None** keeps a container empty as space and conveyor routes allow, including when offloading a docked mining ship. **Player Managed** reserves a container for manual transfers. In-game sorters take priority.
- Per-item quotas let assigned containers replenish to a target without pulling more than needed. Normal production can still pull from eligible storage. Cargo assignments and quotas save automatically and show confirmation after SE2 reports them.
- Control Panel remembers the search and category filters per grid, and Grid Cargo Manager remembers its grid, container, and expanded categories. Each tab has a **Reset View to Default** button that preserves equipment settings, group membership, and cargo rules.
- Expanded terminal controls for ore detectors, antennas, respawn points, timers, pistons, hinges and rotors, mechanical heads, cockpit speed limits, gravity generators, sound blocks, and LCDs.
- A failed equipment snapshot no longer loses the record of a handled Control Panel command.

### Displays and controls

- Radar independently adjusts new-contact discovery and position updates, with defaults of three searches and 15 position updates per second. Landing Assist has its own adjustable feed, defaulting to 10 updates per second.
- Radar reaches 20 km, with 10 km and 20 km zoom levels. Detected hostile contacts always appear within the selected range.
- OCS restores previously open desktop windows with their saved positions and sizes. Desktop windows use themed title bars, and the MFDs use slim cockpit scrollbars.
- OCS third-person zoom bindings apply a slower camera rate. Light dropdown fields and lists use black text.
- Whole-hat third-person orbit preserves camera zoom and avoids recentering during rapid hat movements.
- Added shared module ownership to prevent overlapping hooks when the combined and standalone OCS plugins are loaded together.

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
