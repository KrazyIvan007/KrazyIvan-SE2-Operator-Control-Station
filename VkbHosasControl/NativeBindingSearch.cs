namespace VkbHosasControl;

internal static class NativeBindingSearch
{
    // Use SE2's internal action name so English synonyms also work with localized labels.
    internal static string Aliases(string action) => action switch
    {
        "SpeedBoost" => "run running sprint sprinting dash",
        "BoostMode" => "jetpack boost accelerate thrust",
        "ToggleParkingBrakes" => "dock docking undock undocking park parking connect disconnect connector lock unlock landing gear handbrake parking brake",
        "TerminalScreen" => "open control panel terminal grid management",
        "InventoryScreen" => "inventory cargo storage backpack",
        "ToggleDampeners" => "inertia inertial dampeners dampers brakes stop drift",
        "ToggleRelativeDampeners" => "relative dampeners dampers match velocity speed",
        "ToggleGridPower" => "ship grid power engine on off shutdown start",
        "ToggleShipLights" => "ship grid lights headlights lamps",
        "ToggleHeadLights" => "flashlight torch helmet suit headlamp headlights",
        "Jetpack" => "jet pack jetpack fly flight",
        "MoveUp" => "up ascend rise lift climb",
        "MoveDown" => "down descend lower sink",
        "MoveBack" => "reverse backward backwards",
        "MoveLeft" => "strafe left",
        "MoveRight" => "strafe right",
        "Crouch" => "duck crouch squat sneak",
        "InteractPrimary" => "use interact activate enter exit seat cockpit",
        "MapScreen" => "map gps navigation waypoints",
        "AddMarker" => "create add gps marker waypoint",
        "DeleteMarker" => "remove delete gps marker waypoint",
        "RenameMarker" => "rename edit gps marker waypoint",
        "ToggleCamera" or "CycleCameraMode" => "camera view switch perspective first person third person",
        "ThirdPersonZoomChange" => "camera distance third person zoom in out",
        "ToggleUIVisibility" => "hud interface hide show ui",
        "TakeScreenshot" => "screenshot photo capture screen",
        "OpenColorMenu" => "paint color colour palette",
        "PickPaintColor" => "eyedropper pick sample paint color colour",
        "BlueprintScreen" => "blueprints library designs",
        "OpenToolbar" or "ToolbarScreen" => "toolbar hotbar quickbar block selection",
        "ToggleRadialMenu" => "radial wheel menu",
        "OpenSettings" => "options preferences settings",
        _ => ""
    };

    internal static Se2Binding[] Find(IEnumerable<Se2Binding> source, string? section, string query)
    {
        var rows = source.Where(row => section is null or "All sections" || row.Section == section);
        query = query.Trim();
        if (query.Length == 0) return rows.ToArray();
        var words = query.Split([' ', '\t', '-', '/', '_'], StringSplitOptions.RemoveEmptyEntries);
        // Keep key chords and short literal searches precise. Only expand meaningful terms.
        const StringComparison comparison = StringComparison.CurrentCultureIgnoreCase;
        int Rank(Se2Binding row)
        {
            if (row.Action.Equals(query, comparison)) return 0;
            if (row.Action.Contains(query, comparison) || row.Primary.Contains(query, comparison) ||
                row.Secondary.Contains(query, comparison) || row.Assignment.Contains(query, comparison)) return 1;
            if (words.Length == 0 || query.Length < 3 || row.SearchAliases.Length == 0) return -1;
            return words.All(word => row.Action.Contains(word, comparison) ||
                row.SearchAliases.Split(' ').Any(alias => alias.Equals(word, comparison) ||
                    word.Length >= 3 && alias.StartsWith(word, comparison))) ? 2 : -1;
        }
        return rows.Select(row => (row, rank: Rank(row))).Where(item => item.rank >= 0)
            .OrderBy(item => item.rank).Select(item => item.row).ToArray();
    }
}
