using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static VkbHosasControl.MfdDisplayWindow;

namespace VkbHosasControl;

internal sealed partial class GridControlPanelWindow
{
    private readonly PowerManagementPane powerPane = new();
}

internal sealed class PowerManagementPane : ScrollViewer
{
    private sealed record Reading(double Stored, double Capacity, double Inflow, double Outflow,
        string? StorageUnit, string? FlowUnit);
    private sealed record ElectricalReading(double Generation, double BatteryDischarge, double Demand, double Served,
        double Available, double Spare, string? Unit);
    private sealed record Snapshot(long Sample, Reading Battery, Reading Hydrogen, Reading Oxygen,
        ElectricalReading? Electricity);

    private readonly TextBlock output = new()
    {
        Foreground = Brushes.White, Margin = new Thickness(20), TextWrapping = TextWrapping.Wrap
    };
    private string? scope;
    private Snapshot? baseline;
    private readonly double?[] drain = new double?[3];

    internal PowerManagementPane()
    {
        Content = output;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
    }

    internal void Refresh(JsonElement? frame)
    {
        var id = String(frame, "GridId");
        var current = Member(frame, "Power") is { ValueKind: JsonValueKind.Object } element
            ? element.Deserialize<Snapshot>() : null;
        string? key = current != null && id.Length > 0 ? $"{String(frame, "WorldId")}/{id}" : null;
        if (scope != key)
        {
            baseline = null;
            Array.Clear(drain);
            scope = key;
        }
        var lines = new List<string>();
        if (current is not { Battery: not null, Hydrogen: not null, Oxygen: not null })
            lines.Add("Grid resource telemetry is unavailable. Take a seat on a grid with a local simulation.");
        else
        {
            lines.Add(String(frame, "Ship"));
            lines.Add("");
            lines.Add("Whole-grid electricity");
            if (current.Electricity is { } electricity)
            {
                string unit = string.IsNullOrWhiteSpace(electricity.Unit) ? "game flow units" : electricity.Unit;
                lines.Add($"Generation {electricity.Generation:N2} {unit}  ·  Battery discharge {electricity.BatteryDischarge:N2} {unit}");
                lines.Add($"Demand {electricity.Demand:N2} {unit}  ·  Served {electricity.Served:N2} {unit}");
                lines.Add($"Available output {electricity.Available:N2} {unit}  ·  Spare capacity {electricity.Spare:N2} {unit}");
                lines.Add("Demand includes current battery charging. Spare capacity is available output after local demand. See Docked grids for transfers.");
            }
            else lines.Add("Grid electrical totals unavailable");
            lines.Add("");
            baseline ??= current;
            double elapsed = (current.Sample - baseline.Sample) / 1000d;
            var readings = new[] { current.Battery, current.Hydrogen, current.Oxygen };
            var previous = new[] { baseline.Battery, baseline.Hydrogen, baseline.Oxygen };
            string[] names = ["Battery storage", "Hydrogen tanks", "Oxygen tanks"];
            for (int i = 0; i < readings.Length; i++)
            {
                var reading = readings[i];
                if (elapsed >= 3)
                    drain[i] = elapsed <= 10 && reading.Capacity == previous[i].Capacity
                        ? (previous[i].Stored - reading.Stored) / elapsed : null;
                lines.Add(names[i]);
                if (reading.Capacity > 0)
                {
                    lines.Add($"{reading.Stored:N2} / {reading.Capacity:N2} {reading.StorageUnit}  ({reading.Stored / reading.Capacity:P0})");
                    lines.Add($"Inflow {reading.Inflow:N2}  ·  Outflow {reading.Outflow:N2} {reading.FlowUnit}");
                    lines.Add(drain[i] switch
                    {
                        > 0 and var rate => $"Net drain {rate:N3} {reading.StorageUnit}/s  ·  Time to empty {Endurance(reading.Stored / rate)}",
                        < 0 and var rate => $"Net charge {-rate:N3} {reading.StorageUnit}/s",
                        0 => "Storage steady",
                        _ => "Measuring storage change…"
                    });
                }
                else lines.Add("No storage fitted");
                lines.Add("");
            }
            if (elapsed >= 3 || elapsed < 0) baseline = current;
        }
        lines.Add("Docked grids");
        var connected = Member(frame, "Connected");
        if (Member(connected, "Grids") is { ValueKind: JsonValueKind.Array } grids && grids.GetArrayLength() > 0)
        {
            foreach (var grid in grids.EnumerateArray())
            {
                lines.Add($"{String(grid, "Name")}  ·  {String(grid, "Ownership")}");
                lines.Add($"Power {String(grid, "Power")}  ·  Hydrogen {String(grid, "Hydrogen")}  ·  Oxygen {String(grid, "Oxygen")}");
                if (Member(grid, "Links") is { ValueKind: JsonValueKind.Array } links)
                    foreach (var link in links.EnumerateArray())
                        lines.Add($"{String(link, "LocalName")} ↔ {String(link, "RemoteName")}");
            }
        }
        else lines.Add(String(connected, "Status") is { Length: > 0 } status ? status : "Unavailable");
        var text = string.Join(Environment.NewLine, lines);
        if (output.Text != text) output.Text = text;
    }

    private static string Endurance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds > 86400 * 7) return "over 7 days";
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)time.TotalHours} h {time.Minutes:00} m {time.Seconds:00} s";
    }
}
