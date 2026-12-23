namespace SE2VkbHosas;

internal sealed class PressBindings
{
    private readonly Dictionary<Control, ButtonGesture> states = new();
    internal readonly record struct Control(string Device, int Button, int Hat, int Angle, string? Axis, int Direction);
    private static readonly int[] Modifiers = [16,17,18,91,92];

    // Poll saved flight interrupts alongside the native seat controls. This
    // sees brief stick taps even when the desktop dispatcher misses a poll.
    internal static string? ReadInterrupt(HosasSettings settings, IEnumerable<VkbDevices.Device> devices,
        Func<int,bool> keyDown, bool focused, long now)
    {
        string? result = null;
        foreach (var shortcut in settings.Gestures.Interrupts)
        {
            bool? down = true;
            if (shortcut.Keys.Length != 0)
            {
                if (!focused) down = null;
                else if (!keyDown(shortcut.Keys[^1])) down = false;
                else if (Modifiers.Any(k => shortcut.Keys.Contains(k) != keyDown(k))) down = null;
            }
            foreach (var b in shortcut.Buttons)
            {
                var device = settings.FindDevice(b.Device, devices);
                if (device?.State == null) { down = null; break; }
                if (b.Axis is { } axis)
                {
                    if (settings.Gestures.IsOrbitAxis(b.Device,axis)) { down=null; break; }
                    if (down==true && !device.AxisPressed(axis,b.Direction)) down=false;
                }
                else if (b.PovAngle is int angle)
                {
                    var hats = device.State.PointOfViewControllers;
                    if (down == true && (b.Number > hats.Length || hats[b.Number-1] != angle)) down = false;
                }
                else if (down == true && !device.Pressed(b.Number)) down = false;
            }
            if (shortcut.Gesture.Update(down,now,shortcut.Modes) is { } fired && shortcut.Gesture.Started &&
                ButtonGesture.Mode(fired) == ButtonGesture.Mode(shortcut.Press) &&
                result != "StopAutopilot") result = shortcut.Action;
        }
        return result;
    }

    public HashSet<string> Read(HosasSettings settings,IEnumerable<VkbDevices.Device> devices,Func<int,bool> keyDown,long now,int window,
        string? onlyAction = null, bool shipBoost = false, bool flightActive = false)
    {
        var actions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orbitInputs=settings.HatOrbits.Values.Where(h=>!h.Analog).SelectMany(hat=>hat.ResolvedDirections).Select(direction=>Key(direction.Input)).ToHashSet();
        foreach (var group in settings.Buttons.Where(binding=>!orbitInputs.Contains(Key(binding)) && !settings.Gestures.IsOrbitAxis(binding.Device,binding.Axis)).GroupBy(binding =>
                     Key(binding)))
        {
            if (onlyAction != null && !group.Any(b=>string.Equals(b.Action,onlyAction,StringComparison.OrdinalIgnoreCase))) continue;
            var available = settings.FindDevice(group.Key.Device,devices);
            if (available?.State == null) { states.Remove(group.Key); continue; }
            Add(group.Key,group.First().Read(available),group.Select(binding=>(binding.Action,binding.Press)));
        }
        foreach (var group in settings.KeyboardBindings.Where(binding=>binding.VirtualKey is >= 1 and <= 254).GroupBy(binding=>binding.VirtualKey))
        {
            // In the background, never poll unrelated keyboard keys. Keep all
            // press types on the selected control for consistent timing.
            if (onlyAction != null && !group.Any(b=>string.Equals(b.Action,onlyAction,StringComparison.OrdinalIgnoreCase))) continue;
            Add(new Control("",group.Key,0,0,null,0),keyDown(group.Key),group.Select(binding=>(binding.Action,binding.Press)));
        }
        if (onlyAction != null) actions.RemoveWhere(a=>!string.Equals(a,onlyAction,StringComparison.OrdinalIgnoreCase));
        return actions;

        void Add(Control control,bool pressed,IEnumerable<(string Action,string Press)> bindings)
        {
            if (!states.TryGetValue(control,out var state)) states[control] = state = new ButtonGesture();
            var id = control.Axis != null ? null :
                control.Device.Length == 0 ? PressCatalog.Key(control.Button) :
                    PressCatalog.Control(control.Device,control.Button > 0 ? control.Button : control.Hat,
                        control.Button > 0 ? null : control.Angle);
            bool reserved = shipBoost && id != null && settings.Gestures.IsBoost(id);
            // The autopilot interrupt reader has priority, including on the cancel frame.
            if (reserved && flightActive && settings.Gestures.IsFlightInterrupt(id!))
            {
                state.Update(null, now, PressModes.Single);
                return;
            }
            var modes = id == null ? PressModes.Single : settings.Gestures[id];
            foreach (var b in bindings) modes |= ButtonGesture.Mode(b.Press);
            if (state.Update(pressed,now,modes,window,reserved) is not { } fired) return;
            if (fired == ButtonGesture.ShipHold)
            {
                actions.Add("Boost");
                return;
            }
            foreach (var b in bindings)
                if (b.Press != ButtonGesture.ShipHold && ButtonGesture.Mode(b.Press) == ButtonGesture.Mode(fired))
                    actions.Add(b.Action);
        }
    }

    private static Control Key(ButtonBinding binding) => new(binding.Device,binding.Button,binding.Hat,binding.Angle,binding.Axis,binding.Direction);

    public void Reset() => states.Clear();
}

