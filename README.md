# KrazyIvan's SE2 Controls

A Windows control station for **Space Engineers 2**. Configure dual sticks, HOTAS, pedals, wheels, panels, and gamepads for piloting ships and driving vehicles. Save your setup as a profile and launch SE2 with the included input plugin.

## Download and install

**Requirements:** 64-bit Windows and the Steam edition of Space Engineers 2. The installer includes the .NET desktop runtime, the SE2 input plugin, and the Operator's Manual.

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

## Import controller bindings from another game

In **Profile Manager**, choose **Import Bindings from another game**. Select **Star Citizen** or **Elite Dangerous**, then choose a saved scheme or browse to its folder. Match each source device to a hardware slot, create the new profile, and open **Imported inputs** for that slot. Use **Detect input** on each physical control before its SE2 assignment appears.

The importer proposes the closest available SE2 controller actions. Keyboard, mouse, and modifier combinations require manual setup.

## Compatibility and feedback

VKB dual sticks and a GNX SEM have been used in-game. Other model and firmware combinations still need testing. Elite Dangerous import has been tested with a sample bindings file. Tobii 6 still needs live-device validation, and native TrackIR input is pending.

If a control behaves differently from its diagram, open an issue with your SE2 Controls and SE2 versions, the exact peripheral model, the switch position or input you tried, and what the app detected. A screenshot of that binding view helps.

This is an independent community project for Space Engineers 2. Space Engineers 2 belongs to Keen Software House. Third-party assets and dependencies remain subject to their respective terms.

## Use and permissions

Copyright © 2026 KrazyIvan. All rights reserved in the original application and project materials.

You may download, install, and run official releases free of charge. Please share the official Releases link when recommending the app. Copying beyond what is needed to install and use the app, redistribution, repackaging, modification, and derivative versions require prior written permission, except where applicable law permits otherwise. To request permission, contact KrazyIvan through this repository.

These terms apply to the original application and project materials. Third-party components and assets remain subject to their own terms and notices.
