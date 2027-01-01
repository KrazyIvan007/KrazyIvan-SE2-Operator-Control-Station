namespace SE2DamageMfd.Game;

internal sealed record GridMotionReport(string Kind, string? Blocked, string? Token, string? Notice = null,
    string? SavedKind = null);

// A ticket belongs to a live grid object, not a grid name or a saved profile.
// Never replay a request when a world is reloaded or the seat or motion changes.
internal sealed class GridMotionPermit
{
    private string? seat, kind, token;

    internal GridMotionReport Observe(string seatId, string current, string? blocked)
    {
        if (seat != seatId || kind != current || blocked != null) token = null;
        seat = seatId;
        kind = current;
        if (blocked == null) token ??= Guid.NewGuid().ToString("N");
        return new(current, blocked, token);
    }

    internal string? Consume(string seatId, GridMotionReport report, string? expected, string? target,
        string? requestToken, TimeSpan age, bool rememberOnly=false)
    {
        if (report.Blocked != null) return report.Blocked;
        if (age < TimeSpan.Zero || age > TimeSpan.FromSeconds(3) || requestToken == null ||
            seat != seatId || token != requestToken || report.Token != token || kind != report.Kind ||
            expected != kind || (rememberOnly ? expected != target || expected is not ("Ship" or "Station") :
                (expected, target) is not (("Ship", "Station") or ("Station", "Ship"))))
            return "The grid or its state changed, or the request expired. Check the grid type and try again.";
        token = null;
        return null;
    }

    // Same linear and angular tolerances as a parked Autopilot & Dock receiver.
    internal static bool Stopped(double speedSquared, double spinSquared) =>
        speedSquared >= 0 && speedSquared < .02 * .02 && spinSquared >= 0 && spinSquared < .001 * .001;
}

// Persistent intent is independent of short-lived command tokens and profiles.
// Keep a different record per owner, edition and save. No world-name matching.
internal sealed class SavedGridMotion
{
    private readonly string path;
    private readonly Dictionary<int,string> choices;
    internal SavedGridMotion(string root,Guid world,long owner)
    {
        if (world==Guid.Empty || owner==0) throw new ArgumentException("Missing grid identity");
#if SE2_PLAYTEST
        const string edition = "PlayTest";
#else
        const string edition = "SinglePlayer";
#endif
        path=Path.Combine(root,edition,$"{world:N}-{owner}.json");
        choices=File.Exists(path)
            ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<int,string>>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Invalid grid preferences")
            : new();
    }
    internal bool Any => choices.Count!=0;
    internal string? For(int id) => id>=0 && choices.TryGetValue(id,out var kind) &&
        kind is "Ship" or "Station" ? kind : null;

    internal void Remember(int id,string kind)
    {
        if (id<0 || kind is not ("Ship" or "Station")) throw new ArgumentException("Invalid grid type");
        var updated=new Dictionary<int,string>(choices) { [id]=kind };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,System.Text.Json.JsonSerializer.Serialize(updated));
            File.Move(temp,path,true);
            choices[id]=kind;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
