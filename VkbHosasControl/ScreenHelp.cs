using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal static class ScreenHelp
{
    internal static bool Include(Window w) =>
        w is not (MainWindow or FlightPanelWindow or MfdDisplayWindow or FpsRadarWindow) &&
        !w.Title.StartsWith("About",StringComparison.OrdinalIgnoreCase) &&
        !w.Title.StartsWith("Command Panel",StringComparison.OrdinalIgnoreCase) &&
        !w.Title.Contains("MFD",StringComparison.OrdinalIgnoreCase) &&
        w.Title is not ("FPS Radar Options" or "Detailed Asteroid Scan");

    internal static string Topic(Window w)
    {
        var tabs=w.Content as TabControl ?? (w.Content as Panel)?.Children.OfType<TabControl>().FirstOrDefault();
        if(w.Title is "SE2OCS Grid Management" or "SE2OCS Player Management" &&
            tabs?.SelectedItem is TabItem {Header:string label}) return label;
        if(w is GridLayoutWindow) return "Blueprint/Layout Editor";
        if(w.Owner is Se2BindingsWindow) return "SE2 Keybinds";
        if(w.Owner is GridControlPanelWindow && w.Title is not ("LCD Image Manager" or "Overwrite SE2 sound?") &&
            !w.Title.StartsWith("LCD Screen Management") && !w.Title.StartsWith("OCS-LCDs") &&
            !w.Title.StartsWith("Stocking Targets")) return "Block actions";
        return w.Title.Split([" | "," · "," — "],StringSplitOptions.None)[0];
    }

    internal static Window Create(Window owner)
    {
        string topic=Topic(owner);
        var layout=new DockPanel{ Margin=new Thickness(20) };
        var close=Button("Close","Return to "+topic,(_,_)=>{});
        close.IsCancel=true;
        close.HorizontalAlignment=HorizontalAlignment.Right;
        close.MinWidth=88;
        close.Margin=new Thickness(0,14,0,0);
        DockPanel.SetDock(close,Dock.Bottom);
        layout.Children.Add(close);
        layout.Children.Add(new ScrollViewer { Content=Content(topic),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled });
        return new Window { Title="About "+topic,Owner=owner,Content=layout,Width=540,MinWidth=340,MinHeight=225,
            SizeToContent=SizeToContent.Height,MaxHeight=Math.Min(650,SystemParameters.WorkArea.Height*0.85),
            Background=Shell,Foreground=Ink,FontFamily=new FontFamily("Segoe UI"),FontSize=14,
            WindowStartupLocation=WindowStartupLocation.CenterOwner };
    }

    internal static StackPanel Content(string topic)
    {
        var (summary,steps)=Guide(topic);
        var content=new StackPanel{ Margin=new Thickness(0,6,8,0) };
        var title=Label(topic,Accent,19);
        title.FontWeight=FontWeights.SemiBold;
        content.Children.Add(title);
        Add(content,summary,Ink,14);
        int index=1;
        foreach(string step in steps)
        {
            var row=new DockPanel { Margin=new Thickness(0,9,0,0) };
            var number=Label((index++).ToString("00"),Accent,14); number.Width=32;
            row.Children.Add(number); row.Children.Add(Label(step,Ink,14));
            content.Children.Add(row);
        }
        return content;
    }

    private static (string summary,string[] steps) Guide(string topic) => topic switch
    {
        "Toolbar States" => ("Save multiple personal toolbar templates and use them in any OCS profile or game save on this PC.",[
            "To capture your current toolbar, enter a new name and choose Save Toolbar State. View SE2 copy shows the latest unsaved readings while this screen is open.",
            "Choose Customizer to start from scratch, open a template or edit the SE2 copy. Save As creates a separate template.",
            "Select a saved state, choose Load Toolbar State and confirm Back Up and Load. To undo the most recent load, load Before last load.",
            "OCS never applies changes automatically. Cockpit actions stay separate. SE2 can skip locked, unavailable or save-specific items."]),
        "Toolbar Customizer" => ("Arrange your personal toolbar offline or start from the current game. Templates are shared across your OCS profiles.",[
            "Choose New, select a template and click Open, or use Open SE2 copy. Edits in SE2 refresh the unsaved copy while you work. Your own edits stay separate.",
            "Select a slot and double-click an item, or drag an item into a slot. Drag between slots to swap. Ctrl+Z undoes an edit.",
            "Clear slot removes its contents when applied. Keep in game preserves whatever is in that position.",
            "Save updates a template. Save As makes a new named copy. Apply to SE2 asks first and backs up your current toolbar."]),
        "Save Toolbar Template As" => ("Keep multiple versions of a layout.",["Enter a unique name such as Light armor or Mining kit.","Choose Save As. Apply separately when you want to change SE2."]),
        "Home" => ("OCS connects your controls and displays to Space Engineers 2.",["Choose a profile, set up hardware and save your bindings.","Launch SE2 and open a save. Use Player Management on foot or Grid Management from a seat."]),
        "Profiles" or "Profile Manager" or "Load Saved Profile" => ("Profiles keep different controller layouts and display preferences.",["Select a profile to review or load it. Save Profile As starts an independent copy.","Save changes to the intended profile before switching. Personal toolbar templates remain shared."]),
        "Save Profile As" or "Rename Profile" or "Create New Profile" => ("Name the profile so you can recognize this control setup.",["Enter a unique, descriptive name.","Confirm the name, then check the active profile before saving further changes."]),
        "Saved profile warning" => ("Check the selected profile before continuing.",["Review the differences shown here. Cancel if you need to save your current changes first."]),
        "OCS Keybindings" => ("Map your keyboard and controller inputs to actions in OCS and SE2.",["Select a device and input. Detect it, then choose an action and trigger type.","Test the input and save the changes to your profile."]),
        "Hardware setup" or "Hardware Setup" or "Match saved controllers" => ("Match each physical controller to its OCS entry.",["Each profile starts with six panel slots. In Hardware Setup, click Add Panel for each extra slot. Choose its type, brand and model, then click Identify and press a control on that panel.","For WINWING, choose your base and installed grip. Enter options such as finger lifts or an extension. Identify each SimAppPro device separately. Use Read inputs after changing modes.","Use Add Custom Hardware for an unlisted device. Click Save hardware setup to keep your changes.","Click Remove beside an extra panel to clear its slot and bindings when you save. Click Undo to keep that panel or Cancel to discard all setup changes. Other panels keep their numbers."]),
        "Add Custom Hardware" or "Add custom hardware" or "Name the control" => ("Create a recognizable layout for a device outside the hardware list.",["Choose the connected device and identify its buttons and axes.","Name each control, finish setup and assign actions in OCS Keybindings."]),
        "SE2 Keybinds" or "Duplicate Native Keybinds" or "Review Bindings" => ("Review how inputs map to game actions.",["Find the action or conflicting input. Check whether each action is used seated or on foot.","Change the assignment you intend to replace and review the result before saving."]),
        "Custom Keybind Wizard" => ("Build a reusable action or a sequence of actions.",["Choose the action type, name it and set up its steps.","Save the action, assign an input and test it in the intended game context."]),
        "Incompatible with Boost keybind" => ("Boost needs a continuous hold while seated.",["Try again with a different input for the seated action. The same button can still be used on foot."]),
        "Import Bindings from another game" => ("Start with a control layout from another game.",["Choose the source game and its bindings file.","Match the controllers, review the proposed SE2 assignments and save the profile."]),
        "Orbit Settings" => ("Set how this hat moves the view.",["Adjust the axes and direction. Test movement and centering before saving."]),
        "Eye Tracker Setup" => ("Configure supported eye tracking.",["Connect your tracker and check the tracking signal.","Center your view and adjust the response before returning to the game."]),
        "Force Feedback and Vibration" => ("Tune the physical feedback of a connected device.",["Choose the device and start with a low strength.","Test the response before increasing the level."]),
        "App Settings" => ("Set preferences for the OCS desktop app.",["Adjust display, audio or stream settings. Check which profiles a stream rate change affects.","Save your choices and check the displays you use most."]),
        "Plugin Manager" or "Launch SE2 Directly" => ("Manage the game connection for the edition you play.",["Check the selected game edition and plugin status.","Launch the matching edition, load a save and check the connection in OCS."]),
        "SE2OCS Updates" or "Patch Notes" => ("Review changes and check the available OCS version.",["Read the feature updates, refinements and fixes.","Use the version button on Home to check for updates. Choose Update OCS when you are ready to run the installer."]),
        "Live Status" or "SE2OCS Player Management" => ("See the current character and session readings.",["Connect to a save and check the player name.","Move on foot or enter a seat to see available status readings change."]),
        "GPS" or "GPS Point Info" or "Add GPS Point" or "Edit GPS Point" => ("Manage GPS locations for the current world.",["Choose a point or add one. Check the name, position and visibility.","Set a destination as Home if you want to use Take Me Home."]),
        "New GPS Group" or "Rename GPS Group" or "Move to GPS Group" => ("Organize points on the GPS page.",["Choose the destination group or name the group you are creating.","Confirm the change and check the updated group on the GPS page."]),
        "Session History" => ("Review your recorded play sessions.",["Find a save and compare its recent sessions. Open Live Status for the current session."]),
        "Exploration Journal" => ("Review recorded discoveries for your travels.",["Find the relevant world and entry. Use GPS to manage locations you want to revisit."]),
        "Death Log" => ("Review recorded character deaths.",["Look for the latest event in the current world and review the available location details."]),
        "Personal Notes" or "Faction Manager" => ("Organize notes and link selected pages to an LCD.",["Select a notebook and page, then edit its contents.","Sit on the grid for the first LCD link. Check the target display before applying.","For shared content, check the audience and multiplayer availability."]),
        "Notes Inbox" or "Share Note" => ("Exchange notes with other players.",["Review the sender or recipient and the selected page.","Confirm only the note you intend to share or accept."]),
        "Control Panel" or "SE2OCS Grid Management" or "Block actions" => ("Inspect and operate equipment on your current grid.",["Sit in a control seat and check the grid name.","Choose a block or group. Review the selected targets before changing settings or actions."]),
        "Grid Production Manager" => ("Maintain stock on one grid in Single Player or as a Play Test host.",["Check machines for automation. Ctrl or Shift selects rows for editing.","Set grid targets or use Apply to Selected for machine quotas. Both use shared stock. Mixed values stay unchanged until edited.","Select containers to include their stocking targets while cargo sorting is enabled.","Progression uses unlocked machines, parts for unlocked blocks and their ingredients. Creative lists all supported recipes.","Add another LCD creates another stream row. Enabled production and LCDs resume when the world loads. Pause preserves existing orders."]),
        "Grid Cargo Manager" or "Stocking Targets" => ("Sort dedicated cargo containers in Single Player or as a Play Test host (experimental).",["Connect two cargo containers. Choose the destination and select a category or item. Wait for the saved confirmation.","All accepts overflow. None empties a container. Player Managed reserves it for manual transfers.","Choose Enable Cargo Sorting on Grid. Check the status above the assignments if items stay put.","Set Stocking Target limits how much to pull. Leave it blank for no limit."]),
        "O₂ / H₂ Management" => ("Review gas storage and generator power.",["Review both tank levels together. Generator switches affect both gases.","Select generator rows with Ctrl or Shift. Use Add another LCD to stream to multiple screens."]),
        "Power Management" => ("Check the grid’s power supply and demand.",["Compare generation and consumption. Select blocks with Ctrl or Shift. Changing a mixed setting applies it to every selected block. Use Add another LCD to stream to multiple screens."]),
        "Access Remote Grid" => ("Manage a remote grid when available.",["Check the connection and access requirements shown here. Unavailable controls cannot be used in this session."]),
        "LCD Images" or "LCD Image Manager" or "LCD Screen Management" => ("Display images on selected grid screens.",["Choose an image folder and preview the picture.","Select the LCD, check the fit and apply the image to the intended screen."]),
        "LCD Videos" => ("Set up video playback on a grid screen.",["Add a folder and select a video.","Check the destination LCD and playback settings, then apply."]),
        "OCS-LCDs" => ("Build live information pages for grid LCDs.",["Choose an LCD and add a readout.","Select blocks or groups, review the labels and preview the layout before applying."]),
        "Audio Panel" or "Overwrite SE2 sound?" => ("Assign sounds to sound blocks on the current grid.",["Choose a built-in alert or import a clip, then preview it.","Select the sound block and assign the clip. Check before overwriting an existing sound.","For an autopilot alert, also select that block in Crew alerts."]),
        "Docking Manager" => ("Set up a connector pair for Autopilot & Dock.",["Enable and save receiving ports first. Play Test treats non-hostile players as teammates and requires connector access.","Name and save the pair on the departing ship. While locked, use Set Docking Position to record the angle.","For a flexible arrival, choose Auto-dock near GPS on the Autopilot MFD. Choose your ship connector. Saved pairs have priority. Return to the original seat before docking."]),
        "Building Tools & Help" => ("Use building shortcuts on foot.",["Aim at a real block in build mode to sample it. For transfers, keep the highlighted inventory port in view.","Add an unfinished block to track its remaining parts. A bulk pull keeps the plan.","Use Review Bindings to check native SE2 and OCS shortcuts."]),
        "Grid Project Manager" => ("Plan the layout and materials for a grid.",["Enter dimensions and add planned blocks.","Open Blueprint/Layout Editor to check equipment, walls and access. Save the layout before copying it to SE2."]),
        "Save Project As" => ("Create a separate project from this plan.",["Enter a new project name and save. Open the new project before changing its layout."]),
        "Blueprint/Layout Editor" => ("Arrange the planned building before copying it to SE2.",["Drag equipment into place, rotate it and check walking routes. Ctrl+Z undoes edits.","Save the layout. Equipment outside the footprint or crossing walls is excluded when copying."]),
        _ => ("Use the current selection to set up this part of OCS.",["Review the selected item and any availability messages.","Confirm your changes when ready or close the window to return."])
    };
}
