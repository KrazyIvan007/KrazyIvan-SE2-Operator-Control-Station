using SE2DamageMfd.Game;

namespace SE2DamageMfd;

internal static class CockpitStreamText
{
    private static readonly string[] Pages = ["Cargo", "Systems", "Combat", "Mining", "Connected Grids", "Radio", "GPS"];

    internal static bool Supports(string page) => Array.IndexOf(Pages, page) >= 0;

    internal static string Cycle(string page, int direction)
    {
        int index = Array.IndexOf(Pages, page);
        return index < 0 ? Pages[0] : Pages[(index + direction + Pages.Length) % Pages.Length];
    }

    internal static string Heading(string page) => $"OCS | {page}\n";

    internal static string[] Rows(Frame frame, string page)
    {
        IEnumerable<string>? rows = page switch
        {
            "Systems" => frame.Systems?.Select(system => $"{system.Name}: {system.Detail}"),
            "Cargo" => new[] { $"Used {frame.Cargo.Used:N1} / {frame.Cargo.Capacity:N1} {frame.Cargo.Unit}" }
                .Concat(frame.Cargo.Containers.Select(container => $"{container.Name}: {container.Used:N1} / {container.Capacity:N1}")),
            "Mining" => (frame.Cargo.Ore ?? []).Select(item => $"{item.Name}: {item.Amount:N1}")
                .Concat((frame.Details?.Drills ?? []).Select(drill => $"{drill.Name}: {(drill.Collecting == true ? "Collecting" : drill.Running == true ? "Running" : "Idle")}")),
            "Connected Grids" => frame.Connected?.Grids.Select(grid => $"{grid.Name}: {grid.Ownership}"),
            "Radio" => frame.Radio is { AntennaEnabled: true } radio ? radio.Contacts.Select(contact => contact.Name) : ["Antenna off"],
            "GPS" => frame.Gps?.Points.Where(point => point.Visible).Select(point => $"{point.Name}  {GpsDistance(frame.Gps, point)}"),
            "Combat" => frame.Details?.Weapons.Select(weapon => $"{weapon.Name}: {weapon.LoadedAmmo?.ToString("N0") ?? "—"} loaded"),
            _ => null
        };
        return rows?.Select(SingleLine).ToArray() ?? [];
    }

    private static string SingleLine(string value)
    {
        value = value.Replace('\r', ' ').Replace('\n', ' ');
        return value.Trim();
    }

    internal sealed class Viewport
    {
        private string? page;
        private int offset;
        private long nextScroll;

        internal string Render(string activePage, string[] rows, int visibleRows, int columns, long now)
        {
            if (rows.Length == 0) rows = ["No data available"];
            var lines = rows.SelectMany(row => Wrap(row, columns)).ToArray();
            int last = Math.Max(0, lines.Length - visibleRows);
            if (page != activePage || last == 0)
            {
                page = activePage;
                offset = 0;
                nextScroll = now + 3000;
            }
            else if (offset > last)
            {
                offset = last;
                nextScroll = now + 3000;
            }
            else if (now >= nextScroll)
            {
                offset = offset == last ? 0 : offset + 1;
                nextScroll = now + (offset == 0 || offset == last ? 3000 : 2000);
            }
            return Heading(activePage) + "\n" + string.Join("  \n",
                lines.Skip(offset).Take(visibleRows).Select(EscapeMarkdown));
        }

        private static IEnumerable<string> Wrap(string line, int columns)
        {
            // Keep an offset into long notebook paragraphs instead of copying
            // the remaining paragraph once per LCD row.
            int start = 0;
            while (line.Length - start > columns)
            {
                int split = line.LastIndexOf(' ', start + columns, columns + 1);
                if (split <= start) split = start + columns;
                if (char.IsHighSurrogate(line[split - 1])) split--;
                yield return line[start..split];
                start = split;
                while (start < line.Length && char.IsWhiteSpace(line[start])) start++;
            }
            yield return line[start..];
        }

        private static string EscapeMarkdown(string value) => string.Concat(value.Select(character =>
            char.IsAscii(character) && char.IsPunctuation(character) ? "\\" + character : character.ToString()));
    }

    private static string GpsDistance(GpsReport report, GpsPoint point)
    {
        if (report.CurrentPosition is not { } position) return "";
        double x = point.X - position.X, y = point.Y - position.Y, z = point.Z - position.Z;
        return $"{Math.Sqrt(x * x + y * y + z * z):N0} m";
    }
}
