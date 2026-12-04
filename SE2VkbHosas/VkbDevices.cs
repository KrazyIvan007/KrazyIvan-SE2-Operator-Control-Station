using SharpDX;
using SharpDX.DirectInput;

namespace SE2VkbHosas;

internal sealed class VkbDevices(Action<string> log) : IDisposable
{
    private readonly DirectInput directInput = new();
    private readonly Dictionary<Guid, Device> devices = new();
    private long nextScan;

    internal sealed record Device(DeviceInstance Info, Joystick Stick)
    {
        public JoystickState? State { get; set; }
        public JoystickState? Previous { get; set; }
        public bool Pressed(int number) => number > 0 && number <= (State?.Buttons.Length ?? 0)
            && State!.Buttons[number - 1];
        public bool WasPressed(int number) => number > 0 && number <= (Previous?.Buttons.Length ?? 0)
            && Previous!.Buttons[number - 1];
    }

    internal static bool IsSupported(Guid productGuid, string productName)
    {
        var vendor = BitConverter.ToUInt32(productGuid.ToByteArray()) & 0xffff;
        var model = new string(productName.Where(char.IsLetterOrDigit).ToArray());
        return vendor == 0x231d || (vendor == 0x044f && model.Contains("T16000M",StringComparison.OrdinalIgnoreCase));
    }

    public IEnumerable<Device> Poll(nint window,IEnumerable<string>? configured = null)
    {
        var now = Environment.TickCount64;
        if (now >= nextScan)
        {
            nextScan = now + 2000;
            var attached = directInput.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
                .Where(info => configured == null || IsSupported(info.ProductGuid,info.ProductName)
                    || configured.Any(selector => Guid.TryParse(selector,out var id) ? id == info.InstanceGuid
                        : string.Equals(selector.Trim(),info.ProductName.Trim(),StringComparison.OrdinalIgnoreCase)))
                .ToDictionary(info => info.InstanceGuid);
            foreach (var id in devices.Keys.Where(id => !attached.ContainsKey(id)).ToArray())
            {
                devices[id].Stick.Dispose();
                devices.Remove(id);
                log($"Disconnected controller {id}");
            }
            foreach (var info in attached.Values.Where(info => !devices.ContainsKey(info.InstanceGuid)))
            {
                var stick = new Joystick(directInput, info.InstanceGuid);
                try
                {
                    stick.SetCooperativeLevel(window, CooperativeLevel.Background | CooperativeLevel.NonExclusive);
                    stick.Properties.Range = new InputRange(0, 65535);
                    stick.Acquire();
                    devices.Add(info.InstanceGuid, new Device(info, stick));
                    log($"Controller {info.ProductName.Trim()} | {info.InstanceGuid} | {stick.Capabilities.ButtonCount} buttons");
                }
                catch (SharpDXException)
                {
                    stick.Dispose();
                }
            }
        }

        foreach (var device in devices.Values)
        {
            device.Previous = device.State;
            try
            {
                if (device.State == null)
                    device.Stick.Acquire();
                device.Stick.Poll();
                device.State = device.Stick.GetCurrentState();
            }
            catch (SharpDXException)
            {
                device.State = null;
            }
        }
        return devices.Values;
    }

    public void Dispose()
    {
        foreach (var device in devices.Values)
            device.Stick.Dispose();
        directInput.Dispose();
    }
}

