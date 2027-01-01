using System.Runtime.InteropServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SharpDX.DirectInput;

namespace VkbHosasControl;

internal sealed class HardwareFeedbackTest : StackPanel
{
    internal static string LogFolder => Path.Combine(Path.GetDirectoryName(Profile.Root)!, "HardwareFeedback");

    [StructLayout(LayoutKind.Sequential)]
    private struct Motors
    {
        public ushort Low;
        public ushort High;
    }

    [DllImport("xinput1_4.dll", ExactSpelling = true)]
    private static extern uint XInputSetState(uint index, ref Motors motors);

    internal HardwareFeedbackTest(Window owner, Guid instance,bool directOnly=false)
    {
        Margin = new Thickness(0, 8, 0, 0);
        var row = new WrapPanel();
        var mode = new ComboBox { Width = 185 };
        if (instance != Guid.Empty) mode.Items.Add("DirectInput force feedback");
        if(!directOnly)for (int i = 1; i <= 4; i++) mode.Items.Add($"XInput vibration — Slot {i}");
        mode.SelectedIndex = 0;
        var test = new Button { Content = "Test Feedback", Margin = new Thickness(6, 0, 0, 0) };
        var felt = new Button { Content = "Felt Pulse", IsEnabled = false };
        var noPulse = new Button { Content = "No Pulse Felt", IsEnabled = false, Margin = new Thickness(6, 0, 0, 0) };
        var status = new TextBlock
        {
            Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            Text = "Use the selected device for DirectInput, or choose the Windows controller slot for vibration."
        };
        row.Children.Add(mode);
        row.Children.Add(test);
        Children.Add(row);
        var actuators=new ComboBox { Margin=new Thickness(0,5,0,5),DisplayMemberPath="Name",SelectedValuePath="Offset" };
        if(directOnly)
        {
            Children.Add(actuators);
            test.IsEnabled=false;
            try
            {
                using var di=new DirectInput();
                using var device=new Joystick(di,instance);
                var axes=device.GetObjects().Where(o=>o.MaximumForceFeedback>0).ToArray();
                actuators.ItemsSource=axes;
                if(axes.Length!=0 && device.GetEffects().Any(effect=>effect.Guid==EffectGuid.Sine))
                {
                    actuators.SelectedIndex=0;
                    test.IsEnabled=true;
                    status.Text="Choose a force axis. Test Feedback sends one brief pulse. Keep the controls clear. This does not enable in-game forces.";
                }
                else status.Text="This Windows device does not expose a force axis with a sine effect. Check the driver and SimAppPro mode.";
            }
            catch(SharpDX.SharpDXException ex){status.Text="Feedback unavailable. "+ex.Message;}
        }
        Children.Add(status);
        var observations = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        observations.Children.Add(felt);
        observations.Children.Add(noPulse);
        Children.Add(observations);

        Guid attempt = Guid.Empty;
        void Log(string detail)
        {
            try
            {
                Directory.CreateDirectory(LogFolder);
                var file = Path.Combine(LogFolder, $"HardwareFeedback_{DateTime.Now:yyyyMMdd}_{Environment.ProcessId}.log");
                File.AppendAllText(file, $"{DateTimeOffset.Now:O} [{attempt:N}] {detail.Replace('\r', ' ').Replace('\n', ' ')}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text += " Could not write the feedback log.";
            }
        }
        void Observe(bool detected)
        {
            felt.IsEnabled = noPulse.IsEnabled = false;
            status.Text = detected ? "You reported feeling the pulse." : "You reported feeling no pulse.";
            Log($"Tester reported pulse: {detected}");
        }
        felt.Click += (_, _) => Observe(true);
        noPulse.Click += (_, _) => Observe(false);

        uint? rumblingSlot = null;
        var timer = new DispatcherTimer(DispatcherPriority.Send, owner.Dispatcher) { Interval = TimeSpan.FromMilliseconds(180) };
        void StopRumble()
        {
            timer.Stop();
            if (rumblingSlot is not uint slot) return;
            var off = new Motors();
            XInputSetState(slot, ref off);
            rumblingSlot = null;
        }
        timer.Tick += (_, _) => StopRumble();
        owner.Deactivated += (_, _) => StopRumble();
        owner.Closed += (_, _) => StopRumble();
        test.Click += async (_, _) =>
        {
            StopRumble();
            test.IsEnabled = false;
            felt.IsEnabled = noPulse.IsEnabled = false;
            attempt = Guid.NewGuid();
            Log($"OCS {typeof(App).Assembly.GetName().Version?.ToString(3)}, {RuntimeInformation.OSDescription}, test mode {mode.SelectedItem}");
            try
            {
                if (instance != Guid.Empty && mode.SelectedIndex == 0)
                {
                    var handle = new WindowInteropHelper(owner).Handle;
                    using var directInput = new DirectInput();
                    using var joystick = new Joystick(directInput, instance);
                    var effects = joystick.GetEffects();
                    var caps = joystick.Capabilities;
                    Log($"Product: {joystick.Information.ProductName}; device type: {caps.Type}; capabilities: {caps.Flags}; effects: {string.Join(", ", effects.Select(effect => effect.Name))}");
                    if (!effects.Any(effect => effect.Guid == EffectGuid.Sine))
                    {
                        status.Text = "Windows did not report a standard sine effect for this device.";
                        Log(status.Text);
                        return;
                    }
                    var axis = joystick.GetObjects().FirstOrDefault(item => item.MaximumForceFeedback > 0 &&
                        (!directOnly || Equals(actuators.SelectedValue,item.Offset)));
                    if (axis == null)
                    {
                        status.Text = "Windows did not report a force feedback axis for this device.";
                        Log(status.Text);
                        return;
                    }
                    joystick.SetCooperativeLevel(handle, CooperativeLevel.Foreground | CooperativeLevel.Exclusive);
                    joystick.Acquire();
                    var parameters = new EffectParameters
                    {
                        Flags = EffectFlags.Cartesian | EffectFlags.ObjectOffsets,
                        Duration = 180_000, Gain = 10_000, TriggerButton = -1,
                        Axes = [axis.Offset], Directions = [10_000],
                        Parameters = new PeriodicForce { Magnitude = 700, Period = 60_000 }
                    };
                    using var effect = new Effect(joystick, EffectGuid.Sine, parameters);
                    effect.Start(1);
                    Log($"DirectInput accepted a 180 ms sine pulse at 7% on {axis.Name}.");
                    // Keep the effect and its exclusive acquisition alive only for the short test pulse.
                    await Task.Delay(180);
                    effect.Stop();
                    status.Text = "Force feedback test pulse sent.";
                    felt.IsEnabled = noPulse.IsEnabled = true;
                    return;
                }
                uint slot = (uint)(mode.SelectedIndex - (instance == Guid.Empty ? 0 : 1));
                var motors = new Motors { Low = 8_000, High = 6_000 };
                uint result = XInputSetState(slot, ref motors);
                if (result != 0)
                {
                    status.Text = "Windows did not accept vibration on this XInput slot.";
                    Log($"XInput slot {slot + 1}, result {result}.");
                    return;
                }
                rumblingSlot = slot;
                timer.Start();
                status.Text = "Vibration test pulse sent.";
                Log($"XInput slot {slot + 1} accepted a 180 ms vibration pulse.");
                felt.IsEnabled = noPulse.IsEnabled = true;
            }
            catch (Exception ex) when (ex is SharpDX.SharpDXException or DllNotFoundException or EntryPointNotFoundException or ArgumentException)
            {
                status.Text = $"Feedback test unavailable. {ex.Message}";
                Log($"{ex.GetType().Name} 0x{ex.HResult:X8}: {ex.Message}");
            }
            finally { test.IsEnabled = true; }
        };
    }
}
