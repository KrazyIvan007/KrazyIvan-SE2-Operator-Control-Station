using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace VkbHosasControl;

internal sealed class MfdBoostPreferences
{
    internal bool Enabled { get; set; }
}

internal sealed partial class MfdDisplayWindow
{
    private static readonly Brush BoostGreen = ColorBrush("#73E080");
    private static readonly Brush BoostYellow = ColorBrush("#F6DD64");
    private static readonly Brush BoostOrange = ColorBrush("#F59A45");

    private readonly MfdBoostPreferences? boostPreferences;
    private readonly Action? saveBoostPreferences;
    private UIElement? boostPage;
    private StackPanel? boostBody;
    private CheckBox? boostEnabled;

    private void DrawBoost(JsonElement? snapshot)
    {
        if (boostPage == null) CreateBoostPage();
        if (!ReferenceEquals(pageContent.Content, boostPage))
        {
            pageContent.Content = boostPage;
            lastPageKey = null;
        }

        boostEnabled!.IsChecked = boostPreferences?.Enabled == true;

        var boost = Member(snapshot, "Boost");
        string key = "Boost|" + (boost?.GetRawText() ?? "") + "|" + (boostPreferences?.Enabled == true) + "|" +
            String(snapshot,"GridId") + "|" + Member(snapshot,"HullCells")?.GetRawText();
        if (lastPageKey == key) return;
        lastPageKey = key;

        var body = boostBody!;
        bool solid = Bool(boost,"GroupFound") == true && (boostViews ??= new HullViews()).Update(snapshot,boost);
        KeepViews(body,solid ? boostViews : null);
        if (boost is not { ValueKind: JsonValueKind.Object })
        {
            Add(body, "Sit in a ship cockpit to see reserve thruster telemetry.", Muted);
            return;
        }
        if (Bool(boost, "GroupFound") != true)
        {
            Add(body, "No Boost Thrusters group found on this grid.", Muted);
            return;
        }

        var active = Bool(boost, "Active") == true;
        var status = active ? "Boost active" :
            boostPreferences?.Enabled == true ? "Reserve thrusters standing by" : "Reserve boost disabled";
        body.Children.Insert(0,Label(status,active ? BoostOrange : Muted,12));

        var top = Member(boost, "Top");
        var side = Member(boost, "Side");
        if (solid)
        {
            if (boostViews!.Parent == null) body.Children.Add(boostViews);
        }
        else if (Items(top).Any() || Items(side).Any())
        {
            var silhouettes = new UniformGrid { Rows = 1, Margin = new Thickness(0, 2, 0, 6) };
            silhouettes.Children.Add(Silhouette("TOP VIEW", top, BoostCellColor));
            silhouettes.Children.Add(Silhouette("SIDE VIEW", side, BoostCellColor));
            body.Children.Add(silhouettes);
        }

        var legend = new WrapPanel();
        foreach (var (label, color) in new[]
        {
            ("Idle", BoostGreen), ("Low", BoostYellow), ("Medium", BoostOrange), ("High", Red)
        })
            legend.Children.Add(new TextBlock { Text = label, Foreground = color, Margin = new Thickness(0, 0, 12, 4) });
        body.Children.Add(legend);

        var thrusters = Items(Member(boost, "Thrusters")).ToArray();
        if (thrusters.Length == 0)
        {
            Add(body, "The group has no reserve thrusters available.", Muted);
            return;
        }
        var directions = thrusters.GroupBy(item => String(item, "Direction"))
            .ToDictionary(group => group.Key, group => group.ToArray());
        foreach (var direction in new[] { "Forward", "Backward", "Left", "Right", "Up", "Down" })
        {
            if (!directions.TryGetValue(direction, out var reserves)) continue;
            var measured = reserves.Select(reserve => OptionalNumber(reserve, "Engaged")).OfType<double>().ToArray();
            int running = reserves.Count(reserve => Bool(reserve, "Firing") == true ||
                OptionalNumber(reserve, "Engaged") > 0.005);
            bool outputUnavailable = reserves.Any(reserve => Bool(reserve, "Firing") == true &&
                OptionalNumber(reserve, "Engaged") == null);
            double peak = Math.Clamp(measured.DefaultIfEmpty().Max(), 0, 1);
            var output = outputUnavailable ? "Output unavailable" : $"{peak:P0} peak output";
            Add(body, $"{direction}  ·  {running}/{reserves.Length} engaged  ·  {output}",
                BoostCellColor(outputUnavailable ? 'y' : peak <= 0.005 ? 'g' : peak < 1.0 / 3 ? 'y' : peak < 2.0 / 3 ? 'o' : 'r')!, 12);
        }
    }

    private void CreateBoostPage()
    {
        var header = new StackPanel();
        Add(header, "BOOST", Accent, 14);
        var switches = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        boostEnabled = new CheckBox
        {
            Content = "Enable Boost Thrusters", Foreground = Ink, IsEnabled = boostPreferences != null,
            Margin = new Thickness(0, 0, 12, 3)
        };
        boostEnabled.Click += (_, _) =>
        {
            if (boostPreferences == null) return;
            boostPreferences.Enabled = boostEnabled.IsChecked == true;
            saveBoostPreferences?.Invoke();
            DrawBoost(frame);
        };
        switches.Children.Add(boostEnabled);
        header.Children.Add(switches);

        var content = new StackPanel();
        boostBody = new StackPanel();
        content.Children.Add(boostBody);
        Add(content, "Name the reserve group Boost Thrusters in SE2. In OCS Keybindings, select a button or key and check Hold for ship Boost.", Ink, 12);
        Add(content, "Hold and steer to use reserve thrust. Boost follows movement input immediately. Release to stop. On foot, the same control uses its normal press assignments.", Muted, 12);
        boostPage = StatePanel("Boost", header, content);
    }

    internal void CheckBoostPreview(string path)
    {
        using var document = JsonDocument.Parse("""
            {"Boost":{"GroupFound":true,"Active":true,
              "Top":["    11    ","   1111   ","go111111rg","1111111111"," r111111y ","   1111   ","    gg    "],
              "Side":["   111    "," 11111111 ","gg111111or","  y11111  "],
              "Thrusters":[{"Direction":"Forward","Engaged":1},{"Direction":"Forward","Engaged":0},
                {"Direction":"Left","Engaged":0.42},{"Direction":"Up","Engaged":0.15},{"Direction":"Down","Engaged":0}]}}
            """);
        string previousPage = settings.Page;
        var previousFrame = frame;
        string previousConnection = connection;
        try
        {
            SetPage("Boost");
            Refresh(document.RootElement, "Connected");
            var output = boostBody!.Children.OfType<TextBlock>().FirstOrDefault(text =>
                text.Text.StartsWith("Forward  ·  1/2 engaged", StringComparison.Ordinal));
            if (output?.Foreground != Red)
                throw new InvalidOperationException("Boost direction readout is incorrect.");
            CapturePreview(path);
        }
        finally
        {
            SetPage(previousPage);
            Refresh(previousFrame, previousConnection);
        }
    }

    private static Brush? BoostCellColor(char cell) => cell switch
    {
        '1' => Intact,
        'g' => BoostGreen,
        'y' => BoostYellow,
        'o' => BoostOrange,
        'r' => Red,
        _ => null
    };
}
