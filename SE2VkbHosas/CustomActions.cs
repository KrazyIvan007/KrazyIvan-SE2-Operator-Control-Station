using System.Text.Json;

namespace SE2VkbHosas;

// Discrete cockpit commands shared by OCS bindings, macros and the game plugins.
internal readonly record struct ShipControls(bool Toggle,bool On,bool Off,bool Gear,bool AutoLock)
{
    internal static readonly Dictionary<string,string> Labels=new(StringComparer.OrdinalIgnoreCase)
    {
        ["ShipThrustersToggle"]="SHIP THRUSTERS TOGGLE ON/OFF",
        ["ShipThrustersOn"]="SHIP THRUSTERS ON",
        ["ShipThrustersOff"]="SHIP THRUSTERS OFF",
        ["ToggleLandingGear"]="Toggle Landing Gear On/Off (Lock/Unlock)",
        ["ToggleGearAutoLock"]="Toggle Landing Gear AutoLock On/Off"
    };
    internal static ShipControls Read(IReadOnlySet<string> pressed,IReadOnlySet<string> held)
    {
        bool Edge(string token)=>pressed.Contains(token) && !held.Contains(token);
        return new(Edge("ShipThrustersToggle"),Edge("ShipThrustersOn"),Edge("ShipThrustersOff"),
            Edge("ToggleLandingGear"),Edge("ToggleGearAutoLock"));
    }
    internal bool Engines=>On!=Off || Toggle && !On;
    internal bool? Power(bool allEnabled)=>!Engines ? null : On || !Off && !allEnabled;
    internal static bool? Lock(bool anyLocked,bool locked,bool ready)=>
        anyLocked ? locked ? false : null : ready ? true : null;
}

internal static class NativeButton
{
    // Unsuffixed GUIDs are existing positive bindings. A zero value can step
    // the SE2 toolbar too, so opposing buttons must release rather than hold 0.
    internal static bool Parse(string token, out Guid id, out float amount)
    {
        id = default;
        amount = 1;
        if (!token.StartsWith("game:", StringComparison.OrdinalIgnoreCase)) return false;
        var value = token.AsSpan(5);
        if (value.EndsWith(":-1")) { amount = -1; value = value[..^3]; }
        else if (value.EndsWith(":+1")) value = value[..^3];
        return Guid.TryParse(value, out id);
    }

    internal static void Collect(IReadOnlySet<string> buttons, Action<Guid,float> record)
    {
        foreach (var token in buttons)
        {
            if (!Parse(token, out var id, out var amount)) continue;
            var raw = "game:" + id.ToString("D");
            if (amount > 0 ? buttons.Contains(raw + ":-1") :
                buttons.Contains(raw) || buttons.Contains(raw + ":+1")) continue;
            record(id, amount);
        }
    }
}

// Native sequences run in SE2's own input loop. Keyboard and display sequences
// run in the desktop app. Each sequence uses a single clock and executor.
internal sealed record CustomStep(string Action, int DelayMs, int[]? Keys = null)
{
    internal bool GameAction => NativeButton.Parse(Action, out _, out _) || ShipControls.Labels.ContainsKey(Action) || Action is
        "Dampeners" or "ToggleSpeedLimit" or "Lights" or "ParkingBrake" or "Power" or "GridPowerOn" or
        "GridPowerOff" or "ExitSeat" or "Target" or "TobiiRecenter" or "TobiiToggle" or
        "ThirdPersonZoomIn" or "ThirdPersonZoomOut" or "MoveForward" or "MoveBack" or "StrafeLeft" or
        "StrafeRight" or "LiftUp" or "LiftDown" or "PitchUp" or "PitchDown" or "YawLeft" or
        "YawRight" or "RollLeft" or "RollRight" or "SteerLeft" or "SteerRight";

    internal static bool ValidChord(int[]? keys) => keys is { Length: >= 1 and <= 4 } &&
        keys[^1] is >= 8 and <= 254 and not (16 or 17 or 18 or 91 or 92 or >= 160 and <= 165) &&
        keys.SkipLast(1).All(k => k is 16 or 17 or 18) && keys.Distinct().Count() == keys.Length &&
        !(keys.Contains(18) && keys[^1] is 9 or 27 or 32 or 115) &&
        !(keys.Contains(17) && keys[^1] is 27 or 46);
}

internal sealed record CustomAction(bool Desktop, CustomStep[] Steps)
{
    internal const int MaxSteps = 32, MaxDelay = 60000;
    internal const string Prefix = "custom:";
    internal bool Valid => Steps is { Length: > 0 and <= MaxSteps } &&
        Steps.All(s => s is { Action.Length: > 0, DelayMs: >= 0 and <= MaxDelay } && (Desktop
            ? s.Action == "Keys" ? CustomStep.ValidChord(s.Keys) : s.Keys == null && s.Action.StartsWith("OCS / ", StringComparison.Ordinal)
            : s.Keys == null && s.GameAction));

    internal static Dictionary<string,CustomAction> Read(JsonElement profile)
    {
        var result = new Dictionary<string,CustomAction>(StringComparer.OrdinalIgnoreCase);
        if (!profile.TryGetProperty("CustomActions",out var actions) || actions.ValueKind != JsonValueKind.Object) return result;
        foreach (var item in actions.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 64 || item.Name.Any(char.IsControl)) continue;
            try
            {
                if (item.Value.Deserialize<CustomAction>() is { Valid:true } action) result.TryAdd(Prefix + item.Name,action);
            }
            catch (JsonException) { /* A corrupt sequence must not disable the rest of the profile. */ }
        }
        return result;
    }
}

// One press starts one run. Never sleep the game/UI thread, overlap sequences
// or replay a backlog of late actions. Always leave a release poll between taps.
internal sealed class CustomRun
{
    private CustomAction? current;
    private int index;
    private long due;
    private bool release;
    internal bool Running => current != null;

    internal void Start(CustomAction action, long now)
    {
        if (current != null || !action.Valid) return;
        current = action;
        index = 0;
        due = now + action.Steps[0].DelayMs;
    }

    internal CustomStep? Tick(long now)
    {
        if (release) { release = false; return null; }
        if (current == null || now < due) return null;
        var step = current.Steps[index++];
        release = true;
        if (index == current.Steps.Length) current = null;
        else due = now + current.Steps[index].DelayMs;
        return step;
    }

    internal void Cancel() { current = null; release = false; }
}
