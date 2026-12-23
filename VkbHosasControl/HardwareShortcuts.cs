using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SE2VkbHosas;

namespace VkbHosasControl;

internal sealed record HardwareShortcut(InputId Input, string Press, int[] Keys)
{
    internal string Caption => string.Join(" + ", Keys.Select(MfdBinding.KeyName));
}

public partial class MainWindow
{
    private Button? hardwareShortcutButton;
    private readonly KeyboardOutput shortcutOutput = new();
    private Profile? shortcutProfile;
    private JsonNode? shortcutNode;
    private (InputId Input, HardwareShortcut[] Bindings, PressModes Modes, ButtonGesture Gesture, bool UsesBoost)[] hardwareShortcuts = [];

    private void InitializeHardwareShortcuts()
    {
        var button = new Button { Content = "Send keyboard shortcut…", Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        button.Click += (_, _) => Try(EditHardwareShortcut);
        hardwareShortcutButton = button;
        Inspector.Children.Add(button);
        Closed += (_, _) => shortcutOutput.Cancel();
    }

    internal static HardwareShortcut[] ReadHardwareShortcuts(Profile source) =>
        source.Data["HardwareShortcuts"]?.Deserialize<HardwareShortcut[]>() ?? [];

    private void EditHardwareShortcut()
    {
        if (selectedInput is not { Kind: "Button" or "Hat" } input) return;
        var gameBindings = ReadGameBindings();
        var dialog = new Window
        {
            Owner = this, Title = "Send keyboard shortcut", Width = 560, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Foreground = Foreground,
            Background = Background, FontSize = FontSize, ResizeMode = ResizeMode.NoResize
        };
        var body = new StackPanel { Margin = new Thickness(20) };
        dialog.Content = body;
        body.Children.Add(new TextBlock { Text = selected?.Label ?? input.Display, FontSize = 20 });
        var hint = new TextBlock { Text = "Record one key by itself, or hold Ctrl, Shift, or Alt for a combination. Shortcuts send while SE2 has focus.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        body.Children.Add(hint);
        var rows = new StackPanel();
        body.Children.Add(rows);
        string? capturing = null;
        void ShowRows()
        {
            rows.Children.Clear();
            var saved = ReadHardwareShortcuts(profile);
            foreach (string press in new[] { "Single", "Double", "Long" })
            {
                var shortcut = saved.FirstOrDefault(item => item.Input == input && item.Press == press);
                var row = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
                row.Children.Add(new TextBlock { Text = $"{press} press{(press == "Long" ? " (0.6 s)" : "")} · {shortcut?.Caption ?? "Unassigned"}" });
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                var record = new Button { Content = "Record shortcut", Margin = new Thickness(0, 3, 6, 0) };
                var clear = new Button { Content = "Clear", IsEnabled = shortcut != null };
                record.Click += (_, _) => { capturing = press; hint.Text = $"Press a single key or a key combination for {press.ToLowerInvariant()} press. Esc cancels."; };
                clear.Click += (_, _) => Update(press, null);
                buttons.Children.Add(record);
                buttons.Children.Add(clear);
                row.Children.Add(buttons);
                if (shortcut != null)
                {
                    var conflicts = ShortcutConflicts(shortcut, gameBindings);
                    if (conflicts.Length > 0) row.Children.Add(new TextBlock { Text = conflicts, Foreground = Brushes.Gold, TextWrapping = TextWrapping.Wrap });
                }
                rows.Children.Add(row);
            }
        }
        void Update(string press, int[]? keys)
        {
            var saved = ReadHardwareShortcuts(profile).Where(item => item.Input != input || item.Press != press).ToList();
            if (keys != null) saved.Add(new(input, press, keys));
            profile.Data["HardwareShortcuts"] = JsonSerializer.SerializeToNode(saved);
            Change("Hardware keyboard shortcuts updated.");
            RefreshRelatedShortcuts();
            ShowRows();
        }
        dialog.AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (capturing == null) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { capturing = null; hint.Text = "Capture cancelled."; return; }
            int primary = KeyInterop.VirtualKeyFromKey(key);
            if (e.IsRepeat || primary is < 8 or > 254 or 16 or 17 or 18 or 91 or 92 or >= 160 and <= 165) return;
            if (e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Windows)) { hint.Text = "Choose a shortcut without the Windows key."; return; }
            int[] keys = ShortcutKeys(primary, e.KeyboardDevice.Modifiers);
            string press = capturing;
            capturing = null;
            if (BoostConflict.Reserved(profile, input) &&
                BoostConflict.ForShortcut(new(input, press, keys), gameBindings) is { } conflict)
            {
                if (conflict.Retry(dialog)) capturing = press;
                else hint.Text = "Capture cancelled.";
                return;
            }
            hint.Text = "Shortcut recorded. Save changes to profile to keep it.";
            Update(press, keys);
        }), handledEventsToo: true);
        ShowRows();
        var save = new Button { Content = ProfileSaveLabel, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0,12,0,0) };
        save.Click += (_, _) =>
        {
            capturing = null;
            SaveChangesToProfile(dialog, text => hint.Text = text);
        };
        body.Children.Add(save);
        dialog.ShowDialog();
    }

    internal static Se2Binding[] ReadGameBindings()
    {
        try { return Se2Bindings.Read().Rows; }
        catch (Exception ex) when (ex is System.IO.IOException or System.Text.Json.JsonException or UnauthorizedAccessException
            or InvalidOperationException or FormatException or ArgumentException)
        { return []; }
    }

    private string ShortcutConflicts(HardwareShortcut binding, Se2Binding[] game)
    {
        var native = ShortcutActions(binding, game).Select(row => row.Action).Distinct().Take(5).ToArray();
        var direct = profile.Assignments(binding.Input, binding.Press).Select(GameActions.Display).ToArray();
        bool mfd = profile.ReadMfdBindings().Any(item => item.Keys != null && item.Buttons != null &&
            ((item.Buttons.Length == 0 && item.Keys.SequenceEqual(binding.Keys)) ||
             item.Press == binding.Press && item.Buttons.Any(button => button.Input == binding.Input || button.PovAngle == MfdButton.AnyPovDirection &&
                 button.Input == (binding.Input with { Angle = MfdButton.AnyPovDirection }))));
        return string.Join("\n", new[] {
            native.Length > 0 ? "SE2 keyboard actions: " + string.Join(", ", native) : "",
            direct.Length > 0 ? "This input already triggers: " + string.Join(", ", direct) : "",
            mfd ? "Overlaps an MFD binding." : ""
        }.Where(message => message.Length != 0));
    }

    internal static IEnumerable<Se2Binding> ShortcutActions(HardwareShortcut binding, Se2Binding[] game)
    {
        var expected = binding.Keys.Select(MfdBinding.KeyName).Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return game.Where(row => new[] { row.Primary, row.Secondary }.SelectMany(value => value.Split(" / "))
            .Any(value => expected.SetEquals(value.Split(" + ").Select(Normalize))));

        static string Normalize(string name)
        {
            var text = name.Trim().Replace(" ", "");
            if (text.Equals("Control", StringComparison.OrdinalIgnoreCase)) return "Ctrl";
            return text.Length == 2 && text[0] == 'D' && char.IsDigit(text[1]) ? text[1..] : text;
        }
    }

    private static int[] ShortcutKeys(int primary, ModifierKeys modifiers) =>
        [.. (modifiers.HasFlag(ModifierKeys.Shift) ? new[] { 16 } : []),
         .. (modifiers.HasFlag(ModifierKeys.Control) ? new[] { 17 } : []),
         .. (modifiers.HasFlag(ModifierKeys.Alt) ? new[] { 18 } : []), primary];

    private static void CheckHardwareShortcuts()
    {
        var input = new InputId("left", "Button", "4");
        var profile = Profile.Blank();
        profile.Data["HardwareShortcuts"] = JsonSerializer.SerializeToNode(new HardwareShortcut[]
        {
            new(input, "Single", ShortcutKeys(77, ModifierKeys.None)),
            new(input, "Double", ShortcutKeys(78, ModifierKeys.Alt)),
            new(input, "Long", ShortcutKeys(79, ModifierKeys.Shift))
        });
        var path = System.IO.Path.GetTempFileName();
        try
        {
            profile.Save(path);
            var reloaded = ReadHardwareShortcuts(Profile.Open(path));
            if (reloaded.Length != 3 || reloaded[2].Press != "Long" || reloaded[0].Input != input ||
                !reloaded[0].Keys.SequenceEqual(new[] { 77 }) || reloaded[1].Press != "Double" ||
                !reloaded[1].Keys.SequenceEqual(new[] { 18, 78 }))
                throw new System.IO.InvalidDataException("Hardware shortcuts did not survive a profile save.");
        }
        finally { System.IO.File.Delete(path); }

        var gesture = new ButtonGesture();
        string? Poll(bool? down, long now, bool twice)
        {
            var value = gesture.Update(down, now, twice ? PressModes.Double : PressModes.Single);
            return gesture.Started ? value : null;
        }
        if (Poll(true, 0, false) != null || Poll(false, 20, false) != null ||
            Poll(true, 40, false) != "Single" || Poll(true, 60, false) != null ||
            Poll(false, 90, true) != null || Poll(true, 110, true) != null ||
            Poll(false, 140, true) != null || Poll(true, 190, true) != "Double" ||
            Poll(false, 200, true) != null || Poll(true, 220, true) != null ||
            Poll(null, 230, true) != null || Poll(false, 650, true) != null ||
            Poll(true, 700, true) != null || Poll(false, 720, true) != null ||
            Poll(false, 1050, true) != "Single" || Poll(false, 1100, true) != null)
            throw new System.IO.InvalidDataException("Hardware shortcut press handling failed.");
    }

    private void RefreshHardwareShortcutCache()
    {
        var node = profile.Data["HardwareShortcuts"];
        if (ReferenceEquals(profile, shortcutProfile) && ReferenceEquals(node, shortcutNode)) return;
        shortcutProfile = profile;
        shortcutNode = node;
        hardwareShortcuts = ReadHardwareShortcuts(profile)
            .Where(item => item is { Input.Kind: "Button" or "Hat", Keys.Length: >= 1 and <= 4 } &&
                item.Keys[^1] is >= 8 and <= 254 && item.Keys.Take(item.Keys.Length - 1).All(key => key is 16 or 17 or 18))
            .GroupBy(item => item.Input)
            .Select(group =>
            {
                var id = PressCatalog.Control(group.Key.Device, int.TryParse(group.Key.Value,out int n) ? n : 0,
                    group.Key.Kind == "Hat" ? group.Key.Angle : null);
                return (group.Key, group.ToArray(), pressCatalog[id], new ButtonGesture(), pressCatalog.IsBoost(id));
            }).ToArray();
    }

    private void PollHardwareShortcuts(bool active, Dictionary<string, SE2VkbHosas.VkbDevices.Device>? controllers, bool reserveBoost = false)
    {
        long now = Environment.TickCount64;
        shortcutOutput.Update(active, now, MfdKeyDown);
        foreach (var (input, bindings, modes, gesture, usesBoost) in hardwareShortcuts)
        {
            bool? down = null;
            if (active && !(reserveBoost && usesBoost) && controllers!.TryGetValue(input.Device, out var device) &&
                int.TryParse(input.Value, out int number) && number > 0)
            {
                var pov = device.State!.PointOfViewControllers;
                if (input.Kind == "Button") down = device.Pressed(number);
                else if (number <= pov.Length) down = pov[number - 1] == input.Angle;
            }
            var result = gesture.Update(down, now, modes);
            if (!gesture.Started) continue;
            var shortcut = bindings.FirstOrDefault(item => item.Press == result);
            if (shortcut != null && MfdGameHasFocus()) shortcutOutput.Enqueue(shortcut.Keys);
        }
    }
}

internal sealed class KeyboardOutput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public Event Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct Event
    {
        [FieldOffset(0)] public KeyEvent Key;
        [FieldOffset(0)] public MouseEvent Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyEvent
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public nuint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseEvent
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public nuint Extra;
    }

    private readonly Queue<int[]> pending = new();
    private int[] heldByApp = [];
    private long releaseAt;
    internal bool Idle => pending.Count==0 && heldByApp.Length==0;
    internal bool Failed { get; private set; }

    internal void Enqueue(int[] keys)
    {
        if (pending.Count < 16) pending.Enqueue(keys);
    }

    internal void Update(bool active, long now, Func<int, bool> physicallyHeld)
    {
        Failed=false;
        if (!active)
        {
            Cancel();
            return;
        }
        if (heldByApp.Length != 0)
        {
            if (now < releaseAt) return;
            Release();
            return;
        }
        if (!pending.TryDequeue(out var keys)) return;
        if (physicallyHeld(keys[^1]) || MfdBinding.Modifiers.Any(key => physicallyHeld(key) && !keys.Contains(key))) { Failed=true; return; }
        var own = keys.Distinct().Where(key => !physicallyHeld(key)).ToArray();
        if (own.Length == 0) return;
        heldByApp = own.Take((int)Send(own.Select(key => EventFor(key, false)).ToArray())).ToArray();
        if (heldByApp.Length!=own.Length) { Failed=true; Release(); return; }
        releaseAt = now + 65;
    }

    internal void Cancel()
    {
        pending.Clear();
        Release();
    }

    private void Release()
    {
        if (heldByApp.Length == 0) return;
        var reverse = heldByApp.Reverse().ToArray();
        int released = (int)Send(reverse.Select(key => EventFor(key, true)).ToArray());
        heldByApp = reverse.Skip(released).Reverse().ToArray();
    }

    private static uint Send(Input[] events) => SendInput((uint)events.Length, events, Marshal.SizeOf<Input>());

    private static Input EventFor(int key, bool up) =>
        new() { Type = 1, Data = new Event { Key = new KeyEvent { Key = (ushort)key, Flags = (up ? 2u : 0u) | (key is >= 33 and <= 40 or 45 or 46 or 111 or 144 ? 1u : 0u) } } };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);
}
