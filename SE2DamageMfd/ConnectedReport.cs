namespace SE2DamageMfd;

internal sealed record ConnectedReport(string Status, ConnectedGrid[] Grids);

internal sealed record ConnectedGrid(
    string Id, string Name, double? ExtentMeters, bool? IsStatic, string Ownership,
    double? Used, double? Capacity, ConnectedLink[] Links,
    string Power, string Hydrogen, string Oxygen);

internal sealed record ConnectedLink(
    string Id, string LocalName, string RemoteName, string Power, string Hydrogen, string Oxygen);
