namespace SE2DamageMfd;

internal sealed record DetailReport(
    FlightDetail Flight, ResourceEndurance Battery, ResourceEndurance Hydrogen,
    MechanismDetail[] Mechanisms, WeaponDetail[] Weapons, DrillDetail[] Drills,
    string? InventoryStatus = null);

internal sealed record FlightDetail(
    double? MassKg, double? GravityG, double? StopMeters, double? LiftMarginPercent,
    string Status, bool ActiveGridMassOnly = true);

internal sealed record ResourceEndurance(double? TimeToEmptySeconds, string State);

internal sealed record MechanismDetail(string Id, string Name, string Category, string Value, string State);

internal sealed record WeaponDetail(
    string Name, string Id, double? LoadedAmmo, double? ReserveAmmo, double? ConnectedCargoAmmo, bool? Firing);

internal sealed record DrillDetail(string Name, string Id, bool? Running, bool? Collecting);
