using SE2DamageMfd.Game;

namespace SE2DamageMfd;

internal readonly record struct CellBox(int X, int Y, int Z, int MaxX, int MaxY, int MaxZ);
internal readonly record struct BlockSample(CellBox Box, float Health, string? Name, int[]? Pane = null);
internal sealed record CargoItem(string Name, double Amount);
internal sealed record ContainerReport(string Name, string Location, double Used, double Capacity, CargoItem[] Items, string Kind, bool InTotals);
internal sealed record CargoReport(string Status, double Used, double Capacity, ContainerReport[] Containers,
    string Unit = "kg", CargoItem[]? Ore = null)
{
    public bool Shared { get; init; }
    public bool Loading { get; init; }
}
internal sealed record SystemStatus(string Name, string Detail, double? Percent);
internal sealed record BridgeSwitches(string Thrusters,string Lights,string Gear,string AutoLock);
internal sealed record BridgeFault(int Index,string Name,double Integrity);
internal sealed record RadarContact(double X, double Y, double Z, string Relation, string Kind = "Grid", string? Name = null, double? LengthMeters = null, bool? Static = null, bool LockedTarget = false, bool HasSeatedPlayer = false, string[]? PlayerNames = null);
internal sealed record WorldPosition(double X, double Y, double Z);
internal sealed record RadarReport(double Range, WorldPosition WorldPosition, RadarContact[] Contacts, double? AltitudeAgl = null, bool? InGravity = null, string? System = null, string? Sector = null, string? Planet = null, bool? PlanetKnown = null, TargetScan? CombatScan = null, WorldPosition? Right = null, WorldPosition? Backward = null, WorldPosition? Up = null, double? SpeedMetersPerSecond = null);
internal sealed record TargetScan(bool CrosshairAvailable, ScanResult? Crosshair, ScanResult? ShipForward);
internal sealed record ScanResult(double Angle, TargetReport Grid);
internal sealed record TargetReport(string? Name, double? LengthMeters, bool? Static, double DistanceMeters,
    double? SpeedMetersPerSecond, bool HasSeatedPlayer, string[] PlayerNames);
internal sealed record Frame(string Status, string Ship, int Blocks, int Damaged, int Missing,
    string[] Damage, string[] Top, string[] Side, float[]? Thrust, CargoReport Cargo, RadarReport? Radar, SystemStatus[]? Systems, DetailReport? Details = null, string? GridId = null, string? SeatId = null, string? Seat = null, TargetReport? Target = null, ConnectedReport? Connected = null, bool? TargetTelemetryAvailable = null, string? WorldId = null, RadioReport? Radio = null, GpsReport? Gps = null, BoostReport? Boost = null, ControlPanelReport? ControlPanel = null, LandingReport? Landing = null)
{
    public int[]? HullCells { get; init; }
    // Sparse HullCells row index -> triangles, in thousandths of the block extents.
    public Dictionary<int,int[]>? HullPanes { get; init; }
    public bool HullScanIncomplete { get; init; }
    public bool? SpeedLimitEnabled { get; init; }
    public double? FlightSpeed { get; init; }
    public GroundFlight? BridgeFlight { get; init; }
    public BridgeSwitches? BridgeControls { get; init; }
    public double? BridgeOxygen { get; init; }
    public BridgeFault[]? BridgeFaults { get; init; }
    public CargoManagerReport? CargoManager { get; init; }
    public string? GridManagementUnavailable { get; init; }
    public PlayerActivity? Player { get; init; }
    public Guid? ToolbarSession { get; init; }
    internal double? LcdSpeed { get; init; }
    internal double? LcdAcceleration { get; init; }
    internal LcdBlockReadings? LcdBlocks { get; init; }
    public PowerStorage? Power { get; init; }
    public Ocs.Lcd.NoteBoard[]? NoteBoards { get; init; }
    public CockpitStreamReport? CockpitStreams { get; init; }
    public bool? SeatOccupied { get; init; }
#if SE2_PLAYTEST
    public bool MultiplayerPlaytest => true;
    public bool PlaytestDockingHost { get; init; }
    public bool GuestFlight { get; init; }
    public SE2Core.FlightMember[] FlightMembers { get; init; }=[];
#else
    public bool MultiplayerPlaytest => false;
#endif
}

internal sealed record PlayerVitals(double? Health,double? Oxygen,double? Hydrogen,double? Energy,bool? Jetpack,
    bool? Light,double? AntennaMeters,string? Equipment,int? Ammo,int? Magazine,bool? Unlimited,bool? Reloading,double? Speed,bool? Radio,string? Dampeners,double? Gravity);
internal sealed record PlayerActivity(string Identity, long Sample, string? Grid, bool? OnFoot,
    string? Sector, string? Planet, bool? InGravity, string? SaveName, string? WorldType, string? Mission,
    bool? Alive, PlayerObjective[]? Objectives, WorldPosition? Position = null)
{
    public PlayerVitals? Vitals { get; init; }
    public double? AltitudeAgl { get; init; }
}
internal sealed record PlayerObjective(string Id, string State);
internal sealed record PowerStorage(long Sample, ResourceStorage Battery, ResourceStorage Hydrogen, ResourceStorage Oxygen,
    GridElectricalPower? Electricity = null, GridPowerScope[]? Grids = null, Ocs.Production.PowerSource[]? Sources = null);
internal sealed record GridPowerScope(int Id, string Name, string[] Blocks);
internal sealed record GridElectricalPower(double Generation, double BatteryDischarge, double Demand, double Served,
    double Available, double Spare, string? Unit);
internal sealed record ResourceStorage(double Stored, double Capacity, double Inflow, double Outflow,
    string? StorageUnit, string? FlowUnit);

internal sealed record LandingReport(LandingPair? Nearest, LandingPair? Parking, bool Complete,
    LandingConnector[]? Connectors = null, string? SelectedConnectorId = null, LandingPair? Selected = null)
{
    internal LandingPair? Pair(string? connectorId, bool namedOnly) => !string.IsNullOrEmpty(connectorId)
        ? SelectedConnectorId == connectorId ? Selected : null
        : !string.IsNullOrEmpty(SelectedConnectorId) ? null : namedOnly ? Parking : Nearest;
}
internal sealed record LandingConnector(string Id, string Name);
internal sealed record CargoManagerReport(Guid World, int ProcessId, string Context, CargoSortGrid[] Grids, CargoSortItem[] Catalog, string? CommandId, string? Status, Dictionary<int,Ocs.Production.Monitor>? Production = null,
    Dictionary<int, string>? Sorting = null);
internal sealed record CargoSortGrid(int Id, string Name, bool Enabled, CargoSortContainer[] Containers);
internal sealed record CargoSortContainer(string Id, string Name, bool Connected, string[] Categories, string[] Items,
    bool PlayerManaged = false, bool Dump = false, bool All = false, Dictionary<string, decimal>? Quotas = null);
internal sealed record CargoSortItem(string Id, string Name, string Category);
internal sealed record LandingPair(string Name, double Distance, double Right, double Up, double Ahead,
    double Pitch, double Yaw, double Roll, bool Ready, bool Locked)
{
    public LandingFace? Face { get; init; }
    public bool? PrecisionReady { get; init; }
    // Only a docking scan requests this simulation-side link. It never goes on the wire.
    internal LandingTelemetry.DockingLink? Link { get; init; }
}

internal sealed record LandingFace(double RightX, double RightY, double RightDepth,
    double UpX, double UpY, double UpDepth);

internal sealed record BoostThruster(int X, int Y, int Z, string Direction, double? Engaged, bool Firing);
internal sealed record BoostReport(bool GroupFound, bool Active, BoostThruster[] Thrusters,
    string[] Top, string[] Side);

internal sealed class DamageTracker
{
    private const int Width = 72;
    private const int Height = 28;
    private HashSet<CellBox> _previous = [];
    private readonly Dictionary<CellBox, long> _missing = [];
    private readonly Dictionary<CellBox,int[]> _panes = [];
    private long _baselineUntil;

    internal void Clear()
    {
        _previous.Clear();
        _panes.Clear();
        _missing.Clear();
        _baselineUntil = Environment.TickCount64 + 3000;
    }

    internal Frame Empty(string status) =>
        new(status, "", 0, 0, 0, [], [], [], null, new(status, 0, 0, []), null, null);

    internal Frame Update(string ship, List<BlockSample> blocks, float[]? thrust, CargoReport cargo, RadarReport? radar, SystemStatus[] systems)
    {
        long now = Environment.TickCount64;
        var present = new HashSet<CellBox>();
        var damage = new Dictionary<string, int>();
        int count = 0;
        foreach (var block in blocks)
        {
            present.Add(block.Box);
            if (block.Pane != null) _panes[block.Box] = block.Pane;
            else _panes.Remove(block.Box);
            _missing.Remove(block.Box);
            if (block.Name != null)
            {
                count++;
                damage[block.Name] = damage.GetValueOrDefault(block.Name) + 1;
            }
        }
        if (now >= _baselineUntil)
        {
            foreach (var box in _previous)
                if (!present.Contains(box))
                    _missing[box] = now;
        }
        foreach (var pair in _missing.ToArray())
            if (now - pair.Value > 90000)
                _missing.Remove(pair.Key);
        _previous = present;
        foreach (var box in _panes.Keys.ToArray())
            if (!present.Contains(box) && !_missing.ContainsKey(box)) _panes.Remove(box);
        Dictionary<int,int[]>? panes = null;
        if (_panes.Count != 0)
        {
            panes = [];
            int index = 0, remaining = 73728;
            void AddPane(CellBox box)
            {
                if (_panes.TryGetValue(box,out var coords) && coords.Length <= remaining)
                {
                    panes[index] = coords;
                    remaining -= coords.Length;
                }
                index++;
            }
            foreach (var block in blocks) AddPane(block.Box);
            foreach (var box in _missing.Keys) AddPane(box);
        }

        string[] top = Project(blocks, side: false);
        string[] side = Project(blocks, side: true);
        return new("", ship, blocks.Count, count, _missing.Count,
            damage.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key)
                .Take(30).Select(pair => $"{pair.Value} x {pair.Key}").ToArray(),
            top, side, thrust, cargo, radar, systems) { HullCells = Hull(blocks, true), HullPanes = panes };
    }

    // The old two silhouettes cannot be inverted into a solid. Share one compact
    // list of actual inclusive block bounds for both views, only on page demand.
    internal int[] Hull(List<BlockSample> blocks, bool damage)
    {
        var cells = new int[7 * (blocks.Count + (damage ? _missing.Count : 0))];
        int i = 0;
        void Write(CellBox b, int state)
        {
            cells[i++] = b.X; cells[i++] = b.Y; cells[i++] = b.Z;
            cells[i++] = b.MaxX; cells[i++] = b.MaxY; cells[i++] = b.MaxZ;
            cells[i++] = state;
        }
        foreach (var block in blocks) Write(block.Box, damage && block.Health < .995f ? 2 : 1);
        if (damage) foreach (var box in _missing.Keys) Write(box, 3);
        return cells;
    }

    internal BoostReport? WithBoostSilhouette(List<BlockSample> blocks, BoostReport? boost) =>
        boost == null ? null : boost with
        {
            Top = Project(blocks, side: false, boost.Thrusters),
            Side = Project(blocks, side: true, boost.Thrusters)
        };

    private string[] Project(List<BlockSample> blocks, bool side, BoostThruster[]? boost = null)
    {
        if (blocks.Count == 0)
            return [];
        int minH = int.MaxValue, maxH = int.MinValue, minV = int.MaxValue, maxV = int.MinValue;
        foreach (var block in blocks)
            Expand(block.Box);
        foreach (var box in _missing.Keys)
            Expand(box);

        var raster = new char[Width * Height];
        Array.Fill(raster, '0');
        double scale = Math.Min(Width / (maxH + 1.0 - minH), Height / (maxV + 1.0 - minV));
        double offsetH = (Width - (maxH + 1.0 - minH) * scale) / 2;
        double offsetV = (Height - (maxV + 1.0 - minV) * scale) / 2;
        foreach (var block in blocks)
            Paint(block.Box, boost == null && block.Health < .995f ? '2' : '1');
        if (boost == null)
        {
            foreach (var box in _missing.Keys)
                Paint(box, '3');
        }
        else
        {
            foreach (var thruster in boost.OrderBy(thruster => thruster.Engaged))
            {
                var color = thruster.Engaged switch { null => thruster.Firing ? 'y' : 'g', <= 0 => 'g', < 1d / 3 => 'y', < 2d / 3 => 'o', _ => 'r' };
                Paint(new(thruster.X, thruster.Y, thruster.Z, thruster.X, thruster.Y, thruster.Z), color);
            }
        }

        var rows = new string[Height];
        for (int row = 0; row < Height; row++)
            rows[row] = new string(raster, row * Width, Width);
        return rows;

        void Expand(CellBox box)
        {
            minH = Math.Min(minH, side ? box.Z : box.X);
            maxH = Math.Max(maxH, side ? box.MaxZ : box.MaxX);
            minV = Math.Min(minV, side ? box.Y : -box.MaxZ);
            maxV = Math.Max(maxV, side ? box.MaxY : -box.Z);
        }

        void Paint(CellBox box, char state)
        {
            int x0 = (int)Math.Floor(((side ? box.Z : box.X) - minH) * scale + offsetH);
            int x1 = (int)Math.Ceiling(((side ? box.MaxZ : box.MaxX) + 1.0 - minH) * scale + offsetH);
            int y0 = (int)Math.Floor((maxV - (side ? box.MaxY : -box.Z)) * scale + offsetV);
            int y1 = (int)Math.Ceiling((maxV + 1.0 - (side ? box.Y : -box.MaxZ)) * scale + offsetV);
            for (int y = Math.Clamp(y0, 0, Height); y < Math.Min(y1, Height); y++)
                for (int x = Math.Clamp(x0, 0, Width); x < Math.Min(x1, Width); x++)
                    raster[y * Width + x] = boost == null ? (char)Math.Max(raster[y * Width + x], state) : state;
        }
    }
}

