using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SE2VkbHosas;

namespace VkbHosasControl;

public partial class MainWindow
{
    private readonly DispatcherTimer inputTestTimer = new() { Interval = TimeSpan.FromMilliseconds(36) };
    private readonly Dictionary<Guid,int[]> inputTestNeutral = new();
    private readonly List<(Button Label, InputId[] Inputs)> inputTestLabels = [];
    private static readonly SolidColorBrush InputTestRed = (SolidColorBrush)MfdDisplayWindow.ColorBrush("#A72C3D");

    private void InputTestClick(object sender, RoutedEventArgs e)
    {
        inputTestNeutral.Clear();
        if (InputTestToggle.IsChecked != true)
        {
            StopInputTest("Input test off.");
            return;
        }
        SetStatus("Input test on. Start with sticks at rest, then move or press a detected control.");
        PollInputTest();
        if (InputTestToggle.IsChecked == true) inputTestTimer.Start();
    }

    private void StopInputTest(string message)
    {
        InputTestToggle.IsChecked = false;
        inputTestTimer.Stop();
        foreach (var (label, _) in inputTestLabels) label.ClearValue(BackgroundProperty);
        SetStatus(message);
    }

    private void WatchTestInput(Button label, IEnumerable<InputId?> inputs)
    {
        var known = inputs.OfType<InputId>().Distinct().ToArray();
        if (known.Length != 0) inputTestLabels.Add((label, known));
    }

    private void PollInputTest()
    {
        try
        {
            // Detection uses the previous device sample, so let its poll own the hardware while it is armed.
            var active = new HashSet<InputId>();
            if (capture == null && inputTestLabels.Count != 0)
            {
                hardware ??= new VkbDevices(_ => { });
                var devices = hardware.Poll(new WindowInteropHelper(this).Handle)
                    .Where(device => device.State != null).ToArray();
                var requested = inputTestLabels.SelectMany(label => label.Inputs).Distinct().ToArray();
                foreach (var group in requested.GroupBy(input => input.Device))
                {
                    var matching = devices.Where(device => MatchesDevice(profile.DeviceSelector(group.Key), device)).Take(2).ToArray();
                    if (matching is not [var device] || device.State is not { } state) continue;
                    var axes = Values(state);
                    if (!inputTestNeutral.TryGetValue(device.Info.InstanceGuid, out var neutral))
                        inputTestNeutral.Add(device.Info.InstanceGuid, neutral = axes);
                    foreach (var input in group)
                    {
                        var axis = Array.IndexOf(AxisIds, input.Value);
                        int delta = axis < 0 ? 0 : axes[axis] - neutral[axis];
                        _ = int.TryParse(input.Value, out int number);
                        bool pressed = input.Kind switch
                        {
                            "Button" => device.Pressed(number),
                            "Hat" => number > 0 && number <= state.PointOfViewControllers.Length &&
                                state.PointOfViewControllers[number - 1] == input.Angle,
                            "Axis" => Math.Abs(delta) >= 5000,
                            "AxisDirection" => delta * Math.Sign(input.Angle) >= 5000,
                            _ => false
                        };
                        if (pressed) active.Add(input);
                    }
                }
                foreach (var key in requested.Where(input => input.Kind == "Keyboard"))
                    if (IsActive && int.TryParse(key.Value, out int code) && MfdKeyDown(code)) active.Add(key);
            }
            ShowActiveTestInputs(active);
        }
        catch (Exception error)
        {
            StopInputTest($"Input test stopped. {error.Message}");
        }
    }

    private void ShowActiveTestInputs(HashSet<InputId> active)
    {
        foreach (var (label, inputs) in inputTestLabels)
        {
            if (inputs.Any(active.Contains)) label.Background = InputTestRed;
            else label.ClearValue(BackgroundProperty);
        }
    }

    internal void CheckInputTestPreview()
    {
        UpdateLayout();
        if (Math.Abs(FlightMfdButton.ActualWidth - ControlPanelButton.ActualWidth) > 1 ||
            Math.Abs(FlightMfdButton.ActualWidth + ControlPanelButton.ActualWidth + 6 - LaunchButton.ActualWidth) > 1 ||
            Math.Abs(InputTestToggle.ActualWidth - LaunchButton.ActualWidth) > 1 ||
            Math.Abs(NativeBindingsButton.ActualWidth - LaunchButton.ActualWidth) > 1 ||
            !ReferenceEquals(LaunchActions.Children[LaunchActions.Children.Count - 1], NativeBindingsButton))
            throw new System.IO.InvalidDataException("The reference and auxiliary controls are misaligned with Launch.");
        var axis = inputTestLabels.SelectMany(label => label.Inputs).First(input => input is { Kind: "Axis", Value: "RZ" });
        InputTestToggle.IsChecked = true;
        ShowActiveTestInputs([axis]);
        if (InputTestToggle.Background is not SolidColorBrush toggleBrush || toggleBrush.Color != InputTestRed.Color ||
            inputTestLabels.Any(label => (label.Label.Background == InputTestRed) != label.Inputs.Contains(axis)))
            throw new System.IO.InvalidDataException("Input test highlighted an unrelated control.");
    }

    internal void EndInputTestPreview()
    {
        StopInputTest("Input test off.");
        if (inputTestLabels.Any(label => label.Label.Background == InputTestRed))
            throw new System.IO.InvalidDataException("Input test left a control highlighted after turning off.");
    }
}
