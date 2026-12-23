using System.Diagnostics;
using SharpDX;
using SharpDX.DirectInput;

namespace SE2VkbHosas;

internal sealed class VkbDevices(Action<string> log, bool backgroundDiscovery = false) : IDisposable
{
    private readonly DirectInput directInput = new();
    private readonly Dictionary<Guid, Device> devices = new();
    private long nextScan;
    private long nextScanWarning;
    private Task<(DeviceInstance[] Devices, double Milliseconds)>? discovery;

    internal sealed record Device(DeviceInstance Info, Joystick Stick)
    {
        public JoystickState? State { get; set; }
        public JoystickState? Previous { get; set; }
        // Same threshold as the game's default axis-direction button (.55 after the .06 dead zone).
        public bool AxisPressed(string axis,int direction)
        {
            if (State is not { } s || direction is not (-1 or 1)) return false;
            int raw=axis switch
            {
                "X"=>s.X, "Y"=>s.Y, "Z"=>s.Z,
                "RX"=>s.RotationX, "RY"=>s.RotationY, "RZ"=>s.RotationZ,
                "Slider1" when s.Sliders.Length>0=>s.Sliders[0],
                "Slider2" when s.Sliders.Length>1=>s.Sliders[1],
                _=>32768
            };
            return (raw-32768)*direction >= (direction<0 ? 32768 : 32767)*(.06f+.55f*.94f);
        }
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
        DeviceInstance[]? detected = null;
        if (backgroundDiscovery)
        {
            if (discovery is { IsCompleted: true } completed)
            {
                discovery = null;
                nextScan = now + 2000;
                if (completed.IsCompletedSuccessfully)
                {
                    var result = completed.Result;
                    detected = result.Devices;
                    if (result.Milliseconds >= 8 && now >= nextScanWarning)
                    {
                        nextScanWarning = now + 10000;
                        log($"OCS DirectInput background discovery took {result.Milliseconds:F1} ms ({detected.Length} devices).");
                    }
                }
                else if (now >= nextScanWarning)
                {
                    nextScanWarning = now + 10000;
                    log($"OCS DirectInput background discovery failed: {completed.Exception?.GetBaseException().Message}");
                }
            }
            if (discovery == null && now >= nextScan)
                discovery = Task.Run(() =>
                {
                    using var scanner = new DirectInput();
                    long started = Stopwatch.GetTimestamp();
                    var attached = scanner.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly).ToArray();
                    return (attached, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                });
        }
        else if (now >= nextScan)
        {
            nextScan = now + 2000;
            detected = directInput.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly).ToArray();
        }
        if (detected != null)
        {
            var attached = detected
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
                Joystick? stick = null;
                try
                {
                    stick = new Joystick(directInput, info.InstanceGuid);
                    stick.SetCooperativeLevel(window, CooperativeLevel.Background | CooperativeLevel.NonExclusive);
                    stick.Properties.Range = new InputRange(0, 65535);
                    stick.Acquire();
                    devices.Add(info.InstanceGuid, new Device(info, stick));
                    log($"Controller {info.ProductName.Trim()} | {info.InstanceGuid} | {stick.Capabilities.ButtonCount} buttons");
                }
                catch (SharpDXException)
                {
                    stick?.Dispose();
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
        if (discovery is { } pending)
            _ = pending.ContinueWith(task => { _ = task.Exception; },
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        foreach (var device in devices.Values)
            device.Stick.Dispose();
        directInput.Dispose();
    }
}

