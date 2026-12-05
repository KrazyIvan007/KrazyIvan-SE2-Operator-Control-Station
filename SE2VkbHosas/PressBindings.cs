namespace SE2VkbHosas;

internal sealed class PressBindings
{
    private readonly Dictionary<Control, ClickState> states = new();
    internal readonly record struct Control(string Device, int Button, int Hat, int Angle, string? Axis, int Direction);
    private sealed class ClickState
    {
        public bool Held;
        public long? First;
        public bool SingleActive;
        public bool DoubleActive;
    }

    public HashSet<string> Read(HosasSettings settings,IEnumerable<VkbDevices.Device> devices,Func<int,bool> keyDown,long now,int window)
    {
        var actions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orbitInputs=settings.HatOrbits.Values.SelectMany(hat=>hat.ResolvedDirections).Select(direction=>Key(direction.Input)).ToHashSet();
        foreach (var group in settings.Buttons.Where(binding=>!orbitInputs.Contains(Key(binding))).GroupBy(binding =>
                     Key(binding)))
        {
            var available = settings.FindDevice(group.Key.Device,devices);
            if (available?.State == null) { states.Remove(group.Key); continue; }
            Add(group.Key,group.First().Read(available),group.Select(binding=>(binding.Action,binding.Press)));
        }
        foreach (var group in settings.KeyboardBindings.Where(binding=>binding.VirtualKey is >= 1 and <= 254).GroupBy(binding=>binding.VirtualKey))
            Add(new Control("",group.Key,0,0,null,0),keyDown(group.Key),group.Select(binding=>(binding.Action,binding.Press)));
        return actions;

        void Add(Control control,bool pressed,IEnumerable<(string Action,string Press)> bindings)
        {
            if (!states.TryGetValue(control,out var state))
            {
                states[control] = state = new ClickState { Held = pressed };
                return;
            }
            var hasDouble = bindings.Any(b=>string.Equals(b.Press,"Double",StringComparison.OrdinalIgnoreCase));
            if (!hasDouble)
            {
                if (pressed && (state.SingleActive || !state.Held)) state.SingleActive=true;
                else if (!pressed) state.SingleActive=false;
            }
            else
            {
                if (state.First is long first && now-first >= window)
                {
                    state.First=null;
                    state.SingleActive=state.Held;
                    foreach (var binding in bindings.Where(b=>!string.Equals(b.Press,"Double",StringComparison.OrdinalIgnoreCase)))
                        actions.Add(binding.Action);
                }
                if (pressed && !state.Held)
                {
                    if (state.First.HasValue)
                    {
                        state.First=null;
                        state.SingleActive=false;
                        state.DoubleActive=true;
                    }
                    else state.First=now;
                }
                if (!pressed)
                {
                    state.SingleActive=false;
                    state.DoubleActive=false;
                }
            }
            state.Held=pressed;
            foreach (var binding in bindings)
                if (string.Equals(binding.Press,"Double",StringComparison.OrdinalIgnoreCase) ? state.DoubleActive : state.SingleActive)
                    actions.Add(binding.Action);
        }
    }

    private static Control Key(ButtonBinding binding) => new(binding.Device,binding.Button,binding.Hat,binding.Angle,binding.Axis,binding.Direction);

    public void Reset() => states.Clear();
}

