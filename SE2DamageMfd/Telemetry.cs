using SE2DamageMfd.Game;

namespace SE2DamageMfd;

internal readonly record struct CellBox(int X, int Y, int Z, int MaxX, int MaxY, int MaxZ);
internal readonly record struct BlockSample(CellBox Box, float Health, string? Name);
internal sealed record CargoItem(string Name, double Amount);
internal sealed record ContainerReport(string Name, string Location, double Used, double Capacity, CargoItem[] Items, string Kind, bool InTotals);
internal sealed record CargoReport(string Status, double Used, double Capacity, ContainerReport[] Containers,
    string Unit = "kg", CargoItem[]? Ore = null);
internal sealed record SystemStatus(string Name, string Detail, double? Percent);
internal sealed record RadarContact(double X, double Y, double Z, string Relation, string Kind = "Grid", string? Name = null, double? LengthMeters = null, bool? Static = null, bool LockedTarget = false, bool HasSeatedPlayer = false, string[]? PlayerNames = null);
internal sealed record WorldPosition(double X, double Y, double Z);
internal sealed record RadarReport(double Range, WorldPosition WorldPosition, RadarContact[] Contacts, double? AltitudeAgl = null, bool? InGravity = null, string? System = null, string? Sector = null, string? Planet = null, bool? PlanetKnown = null, TargetScan? CombatScan = null, WorldPosition? Right = null, WorldPosition? Backward = null, WorldPosition? Up = null);
internal sealed record TargetScan(bool CrosshairAvailable, ScanResult? Crosshair, ScanResult? ShipForward);
internal sealed record ScanResult(double Angle, TargetReport Grid);
internal sealed record TargetReport(string? Name, double? LengthMeters, bool? Static, double DistanceMeters,
    double? SpeedMetersPerSecond, bool HasSeatedPlayer, string[] PlayerNames);
internal sealed record Frame(string Status, string Ship, int Blocks, int Damaged, int Missing,
    string[] Damage, string[] Top, string[] Side, float[]? Thrust, CargoReport Cargo, RadarReport? Radar, SystemStatus[]? Systems, DetailReport? Details = null, string? GridId = null, string? SeatId = null, string? Seat = null, TargetReport? Target = null, ConnectedReport? Connected = null, bool? TargetTelemetryAvailable = null, string? WorldId = null, RadioReport? Radio = null, GpsReport? Gps = null, BoostReport? Boost = null, ControlPanelReport? ControlPanel = null);

internal sealed record BoostThruster(int X, int Y, int Z, string Direction, double? Engaged, bool Firing);
internal sealed record BoostReport(bool GroupFound, bool Active, BoostThruster[] Thrusters,
    string[] Top, string[] Side);

internal sealed class DamageTracker
{
    private const int Width = 72;
    private const int Height = 28;
    private HashSet<CellBox> _previous = [];
    private readonly Dictionary<CellBox, long> _missing = [];
    private long _baselineUntil;

    internal void Clear()
    {
        _previous.Clear();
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

        string[] top = Project(blocks, side: false);
        string[] side = Project(blocks, side: true);
        return new("", ship, blocks.Count, count, _missing.Count,
            damage.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key)
                .Take(30).Select(pair => $"{pair.Value} x {pair.Key}").ToArray(),
            top, side, thrust, cargo, radar, systems);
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

