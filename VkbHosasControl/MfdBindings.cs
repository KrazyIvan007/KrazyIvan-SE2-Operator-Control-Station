using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SE2VkbHosas;

namespace VkbHosasControl;

internal sealed record MfdButton(string Device, int Number);

internal sealed record MfdBinding(int Display, string Action, int[] Keys, MfdButton[] Buttons)
{
    internal static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C];
    internal static readonly (string Id, string Label)[] Actions =
    [
        ("ShowHide", "Show / hide"), ("NextPage", "Next page"), ("PreviousPage", "Previous page"),
        ("NextCockpitPage", "Next Cockpit Page"), ("PreviousCockpitPage", "Previous Cockpit Page"),
        ("AlwaysOnTop", "Toggle always on top"), ("ZoomIn", "Radar zoom in"), ("ZoomOut", "Radar zoom out"),
        ("CycleTargetReadout", "Cycle Target Readout"), ("NarrowTargetScan", "Narrow Target Scan"),
        ("WidenTargetScan", "Widen Target Scan"),
        ("ToggleLandingThrustLimit", "Toggle Landing Thrust Limit Assist")
    ];

    [System.Text.Json.Serialization.JsonIgnore]
    public string Caption => string.Join(" + ", Keys.Select(KeyName).Concat(
        Buttons.Select(button => $"{Catalog.Slots.FirstOrDefault(slot => slot.Id == button.Device)?.Label ?? button.Device} · Button {button.Number}")));

    internal static string KeyName(int key) => key switch
    {
        0x10 => "Shift",
        0x11 => "Ctrl",
        0x12 => "Alt",
        _ => KeyInterop.KeyFromVirtualKey(key).ToString()
    };
}

// A pressed shortcut is armed by release. Reset when entering the game or changing profiles.
internal sealed class MfdBindingEdge
{
    private bool armed;

    public bool Update(bool? down, bool active, bool modifiersMatch = true)
    {
        if (down == null || !active) { armed = false; return false; }
        if (!down.Value) { armed = true; return false; }
        var fire = armed && modifiersMatch;
        armed = false;
        return fire;
    }
}

public partial class MainWindow
{
    private static void CheckMfdBindingPersistence()
    {
        var testProfile = Profile.Blank();
        var first = new MfdBinding(0, "ShowHide", [], [new("left", 3), new("right", 7)]);
        var second = new MfdBinding(1, "AlwaysOnTop", [0x11, 0x4D], []);
        testProfile.SetMfdBinding(first.Display, first.Action, first);
        testProfile.SetMfdBinding(second.Display, second.Action, second);
        var restored = testProfile.ReadMfdBindings();
        if (restored.Count != 2 || restored[0].Display != 0 || restored[0].Action != "ShowHide"
            || !restored[0].Buttons.SequenceEqual(first.Buttons) || restored[1].Display != 1
            || restored[1].Action != "AlwaysOnTop" || !restored[1].Keys.SequenceEqual(second.Keys))
            throw new System.IO.InvalidDataException("MFD shortcut profiles did not round-trip independently.");
        testProfile.SetMfdBinding(first.Display, first.Action, null);
        if (testProfile.ReadMfdBindings().Single().Display != 1)
            throw new System.IO.InvalidDataException("Clearing an MFD shortcut affected another window.");

        var edge = new MfdBindingEdge();
        if (edge.Update(true, false) || edge.Update(true, true) || edge.Update(false, true) ||
            !edge.Update(true, true) || edge.Update(true, true) || edge.Update(null, true) ||
            edge.Update(true, true) || edge.Update(false, true) || edge.Update(true, true, false) ||
            edge.Update(true, true) || edge.Update(false, true) || !edge.Update(true, true))
            throw new System.IO.InvalidDataException("MFD shortcut focus, release, or modifier handling failed.");
    }

    private VkbDevices? mfdInput;
    private readonly DispatcherTimer mfdBindingTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private Profile? mfdBindingProfile;
    private JsonNode? mfdBindingJson;
    private (MfdBinding Binding, MfdBindingEdge Edge)[] mfdActiveBindings = [];
    private uint mfdForegroundPid;
    private bool mfdForegroundIsGame;
    private nint mfdForegroundWindow;

    private void InitializeMfdBindings()
    {
        var button = new Button { Content = "MFD bindings", Margin = new Thickness(0, 12, 0, 0) };
        button.Click += (_, _) => OpenMfdBindings(this);
        Inspector.Children.Add(button);
        InitializeHardwareShortcuts();
        mfdBindingTimer.Tick += (_, _) => PollMfdBindings();
        Loaded += (_, _) => mfdBindingTimer.Start();
        Closed += (_, _) => { mfdBindingTimer.Stop(); mfdInput?.Dispose(); };
    }

    internal void OpenMfdBindings(Window owner) => Try(() =>
    {
        var editor = new MfdBindingsWindow(profile, ReadMfdControllerButtons,
            () => Change("MFD shortcuts updated.")) { Owner = owner };
        editor.ShowDialog();
    });

    private Dictionary<string, VkbDevices.Device> MfdControllers()
    {
        // Use the same DirectInput detection/alias rules as the binding inspector.
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return new(StringComparer.OrdinalIgnoreCase);
        mfdInput ??= new VkbDevices(_ => { });
        var devices = mfdInput.Poll(handle).Where(device => device.State != null).ToArray();
        var mapped = new Dictionary<string, VkbDevices.Device>(StringComparer.OrdinalIgnoreCase);
        foreach (var alias in profile.Aliases)
        {
            var matches = devices.Where(device => MatchesDevice(profile.DeviceSelector(alias), device)).Take(2).ToArray();
            if (matches.Length == 1) mapped.Add(alias, matches[0]);
        }
        return mapped;
    }

    private HashSet<MfdButton> ReadMfdControllerButtons() => MfdControllers()
        .OrderByDescending(pair => Guid.TryParse(profile.DeviceSelector(pair.Key), out _))
        .DistinctBy(pair => pair.Value.Info.InstanceGuid)
        .SelectMany(pair => pair.Value.State!.Buttons.Select((down, index) => (down, index))
            .Where(button => button.down).Select(button => new MfdButton(pair.Key, button.index + 1))).ToHashSet();

    private void PollMfdBindings()
    {
        try
        {
            var node = profile.Data["MfdBindings"];
            if (!ReferenceEquals(mfdBindingProfile, profile) || !ReferenceEquals(mfdBindingJson, node))
            {
                mfdBindingProfile = profile;
                mfdBindingJson = node;
                mfdActiveBindings = profile.ReadMfdBindings().Where(binding => binding.Display is >= 0 and < 4
                    && MfdBinding.Actions.Any(action => action.Id == binding.Action)
                    && binding.Keys != null && binding.Buttons != null && binding.Keys.Length + binding.Buttons.Length > 0)
                    .Select(binding => (binding, new MfdBindingEdge())).ToArray();
            }
            RefreshHardwareShortcutCache();
            if (mfdActiveBindings.Length == 0 && hardwareShortcuts.Length == 0) return;
            var active = MfdGameHasFocus();
            var controllers = active && (hardwareShortcuts.Length > 0 || mfdActiveBindings.Any(item => item.Binding.Buttons.Length != 0))
                ? MfdControllers() : null;
            PollHardwareShortcuts(active, controllers);
            foreach (var (binding, edge) in mfdActiveBindings)
            {
                bool? down = null;
                var modifiersMatch = true;
                if (active && (binding.Buttons.Length == 0 || binding.Buttons.All(button => controllers!.ContainsKey(button.Device))))
                {
                    down = (binding.Keys.Length == 0 || MfdKeyDown(binding.Keys[^1])) &&
                           binding.Buttons.All(button => controllers![button.Device].Pressed(button.Number));
                    if (down.Value && binding.Keys.Length != 0)
                        modifiersMatch = MfdBinding.Modifiers.All(key => binding.Keys.Contains(key) == MfdKeyDown(key));
                }
                if (edge.Update(down, active, modifiersMatch)) MfdCommand(binding.Display, binding.Action);
            }
        }
        catch (Exception ex)
        {
            foreach (var (_, edge) in mfdActiveBindings) edge.Update(null, false);
            PollHardwareShortcuts(false, null);
            SetStatus("Shortcut input: " + ex.Message);
        }
    }

    internal static bool MfdKeyDown(int key) => (MfdGetAsyncKeyState(key) & 0x8000) != 0;

    private bool MfdGameHasFocus()
    {
        var window = MfdGetForegroundWindow();
        if (window == mfdForegroundWindow) return mfdForegroundIsGame;
        mfdForegroundWindow = window;
        _ = MfdGetWindowThreadProcessId(window, out var pid);
        if (pid == mfdForegroundPid) return mfdForegroundIsGame;
        mfdForegroundPid = pid;
        mfdForegroundIsGame = false;
        if (pid == 0) return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            mfdForegroundIsGame = process.ProcessName.Equals("SpaceEngineers2", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { }
        return mfdForegroundIsGame;
    }

    [DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
    private static extern short MfdGetAsyncKeyState(int key);

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern nint MfdGetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
    private static extern uint MfdGetWindowThreadProcessId(nint window, out uint pid);
}
