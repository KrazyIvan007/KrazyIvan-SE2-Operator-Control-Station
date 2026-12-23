namespace Ocs.Lcd;

// The caller scopes the candidates to the active pilot and grid (or text seat).
// The same MFD can supply Radar and Topo simultaneously. Docking belongs to Topo.
internal static class LcdStreamRoute
{
    internal static bool MovesFrom(string destination, string page, int slot,
        string candidate, string? sourcePage, int sourceSlot) =>
        slot is >= 1 and <= 4 && sourceSlot == slot && sourcePage == page && candidate != destination;
}

// Shared by the desktop and the Single Player plugin. A saved assignment keeps
// its initial settings until the matching seat reports a current MFD layout.
internal sealed record LcdRadarView(int Range, int Contacts, int Details, bool ShowGps, bool ShowRadio,
    string[]? Frequencies, Dictionary<string,string>? Colors, LcdTopoView? Topo = null, LcdLandingView? Landing = null)
{
    internal static bool IsGraphic(string? page) => page is "Radar" or "Ground Radar" or "Landing Assist";
    // An assignment stores just its own view. A live heartbeat supplies all views.
    internal bool Matches(string page) => IsGraphic(page) &&
        (page == "Ground Radar") == (Topo != null) && (page == "Landing Assist") == (Landing != null);
    internal bool Valid => Landing is not { Valid:false } && Topo is not { Valid:false } && Range is 100 or 250 or 500 or 1000 or 2000 or 5000 or 10000 or 20000 &&
        Contacts is >= 0 and <= 15 && Details is >= 0 and <= 15 &&
        (Frequencies == null || Frequencies.Length <= 256 && Frequencies.All(x => x is { Length: <= 96 })) &&
        (Colors == null || Colors.Count <= 16 && Colors.All(c => c.Key.Length <= 40 && c.Value is { Length: 7 or 9 }));
}

internal sealed record LcdLandingView(int Range, string? ConnectorId, bool NamedOnly, bool HighlightLockable,
    string ShipColor, string TargetColor, string AlignedColor)
{
    internal bool Valid => Range is >= 10 and <= 100 && Range % 10 == 0 && ConnectorId is not { Length: > 96 } &&
        Hex(ShipColor) && Hex(TargetColor) && Hex(AlignedColor);
    internal static bool Hex(string? color) => color is { Length:7 } && color[0]=='#' &&
        int.TryParse(color.AsSpan(1), System.Globalization.NumberStyles.AllowHexSpecifier, null, out _);

    internal static bool Aligned(bool? precision, double right, double up, double pitch, double yaw, double roll) =>
        precision != false && right*right + up*up <= .025*.025 && pitch*pitch + yaw*yaw + roll*roll <= 1;
}

internal sealed record LcdTopoView(int Meters, bool Auto, bool Manual, int DockRange, int Transparency,
    double Yaw, double Tilt, double DockYaw, double DockPitch, double Zoom, int AsteroidStyle = 0, bool SpaceCloseUp = false, int? SpaceMeters = null, double MapZoom = 1)
{
    internal int RangeFor(bool space) => space ? SpaceMeters ?? (SpaceCloseUp ? 100 : Meters) : Meters;
    private static bool ValidRange(int meters) => meters == 500 || meters is >= 1000 and <= 10000 && meters % 1000 == 0;
    internal bool Valid => ValidRange(Meters) && (SpaceMeters is null or 100 || ValidRange(SpaceMeters.Value)) &&
        !(Auto && Manual) && DockRange is >= 20 and <= 5000 && Transparency is >= 0 and <= 100 &&
        double.IsFinite(Yaw) && double.IsFinite(Tilt) && double.IsFinite(DockYaw) &&
        double.IsFinite(DockPitch) && Zoom is >= .25 and <= 64 && MapZoom is >= .25 and <= 64;
    internal bool ShowDock(bool automatic) => Manual || Auto && automatic;
}
