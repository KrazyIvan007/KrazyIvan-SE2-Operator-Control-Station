using System.Text.Json;
using System.Threading;

namespace SE2VkbHosas;

[Flags]
internal enum PressModes { Single = 1, Double = 2, Long = 4 }

// Shared by the game input loop and the desktop MFD / key output loops.
// Held actions stay asserted. One-shot consumers use Started.
internal sealed class ButtonGesture
{
    internal const int DoubleMs = 350, LongMs = 600;
    internal const string ShipHold = "ShipHold";
    private bool armed, held;
    private bool shipHold;
    private long? first;
    private string? active;
    internal bool Started { get; private set; }

    internal static PressModes Mode(string? value) =>
        string.Equals(value, "Long", StringComparison.OrdinalIgnoreCase) ? PressModes.Long :
        string.Equals(value, "Double", StringComparison.OrdinalIgnoreCase) ? PressModes.Double : PressModes.Single;

    internal string? Update(bool? down, long now, PressModes modes, int window = DoubleMs, bool reserveForBoost = false)
    {
        Started = false;
        // Do not carry an on-foot tap, or an already held switch, across a seat change.
        if (down == null || shipHold != reserveForBoost)
        {
            shipHold = reserveForBoost;
            armed = down == false;
            held = false;
            first = null;
            return active = null;
        }
        if (!armed)
        {
            armed = down == false;
            return null;
        }
        bool pressed = down.Value, rising = pressed && !held, released = !pressed && held;
        held = pressed;
        if (active != null)
        {
            if (!pressed) active = null;
            return active;
        }
        bool twice = (modes & PressModes.Double) != 0, hold = (modes & PressModes.Long) != 0;
        string? Fire(string name, bool continuous)
        {
            first = null;
            Started = true;
            active = continuous ? name : null;
            return name;
        }
        if (shipHold) return rising ? Fire(ShipHold, true) : null;
        if (first is long start)
        {
            long age = now - start;
            if (rising && twice && age < window) return Fire("Double", true);
            if (hold && !rising && (pressed || released) && age >= LongMs)
                return Fire("Long", pressed);
            if ((!hold || !pressed || rising) && (!twice || age >= window))
            {
                var result = Fire("Single", pressed && !rising);
                if (rising) first = now;
                return result;
            }
        }
        if (rising)
        {
            if (!twice && !hold) return Fire("Single", true);
            first = now;
        }
        return null;
    }
}

// A single input can be used in more than one editor. All consumers must
// wait for the same competing gestures, even when the other action is in OCS.
internal sealed class PressCatalog
{
    internal sealed record Button(string Device, int Number, int? PovAngle = null, string? Axis = null, int Direction = 0)
    {
        internal string Id => Axis==null ? Control(Device,Number,PovAngle) : AxisId(Device,Axis,Direction);
    }
    internal static string AxisId(string device,string axis,int direction) => $"A{device.Length}:{device}:{axis}:{direction}";
    private readonly HashSet<(string Device,string Axis)> orbitAxes = new();
    internal bool IsOrbitAxis(string device,string? axis) => axis!=null && orbitAxes.Contains((device,axis));
    internal sealed record Shortcut(int Display, string Action, int[] Keys, Button[] Buttons, string Press = "Single")
    {
        internal readonly ButtonGesture Gesture = new();
        internal PressModes Modes;
    }
    private readonly Dictionary<string, PressModes> modes = new();
    private readonly HashSet<string> boostInputs = new();
    private readonly HashSet<string> flightInterruptInputs = new();
    internal bool IsBoost(string id) => boostInputs.Contains(id);
    internal bool IsFlightInterrupt(string id) => flightInterruptInputs.Contains(id);
    internal bool UsesBoost(int[] keys, IEnumerable<Button> buttons) =>
        keys.Any(k => IsBoost(Key(k))) || buttons.Any(b => b.PovAngle == -1
            ? Enumerable.Range(0,8).Any(i => IsBoost(Control(b.Device,b.Number,i*4500)))
            : IsBoost(b.Id));
    internal readonly List<Shortcut> Interrupts = [];
    internal static string Key(int key) => $"K{key}";
    internal static string Control(string device, int number, int? angle) => $"B{device.Length}:{device}:{number}:{angle}";
    internal static string Chord(int[] keys, IEnumerable<string> buttons) =>
        string.Join("|", keys.Select(Key).Concat(buttons).OrderBy(k => k, StringComparer.Ordinal));
    internal PressModes this[string id] => modes.GetValueOrDefault(id, PressModes.Single);
    internal static PressCatalog Read(JsonElement profile)
    {
        var result = new PressCatalog();
        IEnumerable<JsonElement> Rows(string name) => profile.TryGetProperty(name, out var items) &&
            items.ValueKind == JsonValueKind.Array ? items.EnumerateArray() : [];
        static int Num(JsonElement e, string name) => e.TryGetProperty(name, out var n) &&
            n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var v) ? v : 0;
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var t) &&
            t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        if (profile.TryGetProperty("HatOrbits",out var hats) && hats.ValueKind==JsonValueKind.Object)
            foreach(var entry in hats.EnumerateObject())
            {
                var hat=entry.Value;
                if (hat.ValueKind!=JsonValueKind.Object || !hat.TryGetProperty("Analog",out var analog) ||
                    analog.ValueKind!=JsonValueKind.True) continue;
                foreach(var name in new[]{"Horizontal","Vertical"})
                    if(hat.TryGetProperty(name,out var channel) && channel.ValueKind==JsonValueKind.Object)
                        result.orbitAxes.Add((Str(channel,"Device"),Str(channel,"Axis")));
            }
        void Add(string id, string press) => result.modes[id] = result[id] | ButtonGesture.Mode(press);
        void AddInput(string id, JsonElement row)
        {
            if (Str(row,"Action").Equals("Boost", StringComparison.OrdinalIgnoreCase)) result.boostInputs.Add(id);
            if (Str(row,"Press") != ButtonGesture.ShipHold) Add(id,Str(row,"Press"));
        }
        foreach (var row in Rows("Buttons").Where(e => e.ValueKind == JsonValueKind.Object))
        {
            int button = Num(row, "Button"), hat = Num(row, "Hat");
            if (button > 0 || hat > 0)
                AddInput(Control(Str(row,"Device"), button > 0 ? button : hat, button > 0 ? null : Num(row,"Angle")), row);
        }
        foreach (var row in Rows("KeyboardBindings").Where(e => e.ValueKind == JsonValueKind.Object))
            AddInput(Key(Num(row,"VirtualKey")), row);
        foreach (var row in Rows("HardwareShortcuts").Where(e => e.ValueKind == JsonValueKind.Object))
            if (row.TryGetProperty("Input",out var i) && i.ValueKind == JsonValueKind.Object &&
                Str(i,"Kind") is "Hat" or "Button" && int.TryParse(Str(i,"Value"),out int num))
                Add(Control(Str(i,"Device"), num, Str(i,"Kind") == "Hat" ? Num(i,"Angle") : null), Str(row,"Press"));
        static string Id(Shortcut s) => Chord(s.Keys, s.Buttons.Select(b => b.Id));
        foreach (var row in Rows("MfdBindings"))
        {
            Shortcut? s;
            try { s = row.Deserialize<Shortcut>(); }
            catch (JsonException) { continue; }
            if (s?.Keys == null || s.Buttons == null || s.Keys.Length + s.Buttons.Length == 0 ||
                s.Buttons.Any(b => b == null || string.IsNullOrEmpty(b.Device) ||
                    (b.Axis==null ? b.Number<1 : b.Direction is not (-1 or 1) || s.Press!="Single")) ||
                s.Keys.Any(k => k is < 1 or > 254)) continue;
            Add(Id(s),s.Press);
            if (s.Display == -1 && s.Action is "CancelAutopilot" or "StopAutopilot") result.Interrupts.Add(s);
        }
        foreach (var s in result.Interrupts)
        {
            s.Modes = result[Id(s)];
            foreach (var k in s.Keys) result.flightInterruptInputs.Add(Key(k));
            foreach (var b in s.Buttons) result.flightInterruptInputs.Add(b.Id);
        }
        return result;
    }
}

// Desktop shortcuts run independently of the game. Share only the seat's ready bit,
// even when the Boost page is hidden. No file I/O or waiting in the input loop.
internal sealed class BoostShortcutSignal : IDisposable
{
    private EventWaitHandle? signal;
    private uint process;
    private bool current;

    private EventWaitHandle? ForProcess(uint pid)
    {
        if (process == pid) return signal;
        Dispose();
        process = pid;
        if (pid != 0 && OperatingSystem.IsWindows())
        {
            try { signal = new EventWaitHandle(false, EventResetMode.ManualReset, $@"Local\SE2OCS.Boost.{pid}"); }
            catch (Exception e) when (e is UnauthorizedAccessException or System.IO.IOException or WaitHandleCannotBeOpenedException) { }
        }
        return signal;
    }

    internal void Set(bool enabled)
    {
        if (current == enabled) return;
        var handle = ForProcess((uint)Environment.ProcessId);
        if (enabled) handle?.Set(); else handle?.Reset();
        current = enabled;
    }

    internal bool Read(uint pid) => ForProcess(pid)?.WaitOne(0) == true;

    public void Dispose()
    {
        if (current) signal?.Reset();
        signal?.Dispose();
        signal = null;
        current = false;
        process = 0;
    }
}
