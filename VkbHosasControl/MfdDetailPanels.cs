using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace VkbHosasControl;

internal sealed partial class MfdDisplayWindow
{
    private static readonly Brush Ok = ColorBrush("#85E8AA");
    private static readonly Brush AmmoOrange = ColorBrush("#FFA956");
    private static readonly string[] CargoKinds = ["Cargo", "Drills", "Connectors", "Ejectors", "Weapons", "Personal", "Other"];
    private static readonly string[] SystemGroups = ["Landing Gear", "Connectors", "Rotors", "Hinges", "Pistons"];

    private bool IsNewMining(JsonElement data)
    {
        var cargo = Member(data,"Cargo");
        var key = $"Mining|{GridIdentity(data)}|{MfdUnits.For(data)}|{String(cargo,"Status")}|" +
            $"{Number(cargo,"Used")}|{Number(cargo,"Capacity")}|{Member(cargo,"Ore")?.GetRawText()}|" +
            Member(Member(data,"Details"),"Drills")?.GetRawText();
        if (lastPageKey == key) return false;
        lastPageKey = key;
        return true;
    }

    private static int CargoKindOrder(string kind)
    {
        int position = Array.IndexOf(CargoKinds, kind);
        return position >= 0 ? position : CargoKinds.Length;
    }

    private UIElement Cargo(JsonElement snapshot)
    {
        var cargo = Member(snapshot,"Cargo");
        var header = new StackPanel();
        var body = new StackPanel();
        var cargoStatus = String(cargo,"Status");
        var containers = Items(Member(cargo,"Containers"))
            .OrderBy(container => CargoKindOrder(String(container, "Kind")))
            .ThenByDescending(container => Number(container, "Capacity")).ToArray();
        var units = MfdUnits.For(snapshot);
        var unit = String(cargo,"Unit");
        string Quantity(double value) => unit is "" or "kg" ? units.Mass(value) : $"{value:N1} {unit}";

        if (cargo != null && cargoStatus.Length == 0)
        {
            double used = Number(cargo,"Used"), capacity = Number(cargo,"Capacity");
            var ratio = Percent(used,capacity);
            Add(header,capacity > 0 ? $"CARGO / {ratio:N0}% FULL" : "CARGO / NO BULK CAPACITY",Accent,14);
            AddBar(header,ratio);
            Add(header,$"{Quantity(used)} / {Quantity(capacity)}  ·  Bulk cargo only",Muted,12);
        }
        else Add(header,"CARGO / ITEM INVENTORIES",Accent,14);
        if (Bool(cargo,"Shared")==true)
            Add(header,Bool(cargo,"Loading")==true ? "Loading accessible inventories… · Partial totals" :
                "SE2 terminal inventories · Read only",Muted,12);

        var filters = new WrapPanel { Margin = new Thickness(0,2,0,4) };
        foreach (var kind in CargoKinds)
        {
            var filter = new CheckBox
            {
                Content=kind, IsChecked=!settings.HiddenCargoKinds.Contains(kind), Foreground=Ink,
                Margin=new Thickness(0,0,9,3), FontSize=11
            };
            WindowChrome.SetIsHitTestVisibleInChrome(filter,true);
            filter.Click += (_,_) =>
            {
                if (filter.IsChecked == true) settings.HiddenCargoKinds.Remove(kind);
                else settings.HiddenCargoKinds.Add(kind);
                lastPageKey = null;
                DrawPage();
                changed();
            };
            filters.Children.Add(filter);
        }
        header.Children.Add(filters);
        if (cargo == null || cargoStatus.Length != 0)
        {
            Add(body,cargoStatus.Length > 0 ? cargoStatus : "Cargo telemetry unavailable",Muted);
            return StatePanel("Cargo",header,body);
        }

        var identity = GridIdentity(snapshot);
        // Inventory quantities use the same units as the container rows, independent of bulk mass.
        var totals = containers.SelectMany(c=>Items(Member(c,"Items")))
            .GroupBy(item=>String(item,"Name").Trim(),StringComparer.OrdinalIgnoreCase)
            .OrderBy(group=>group.Key,StringComparer.CurrentCultureIgnoreCase).ToArray();
        var summary = new StackPanel { Margin=new Thickness(18,2,4,6) };
        if (totals.Length==0) Add(summary,"No items reported",Muted,12);
        foreach (var group in totals)
        {
            var line=new DockPanel { Margin=new Thickness(0,1,0,1) };
            var count=Label($"{group.Sum(item=>Number(item,"Amount")):N2}",Accent,12);
            count.Margin=new Thickness(10,0,0,0);
            DockPanel.SetDock(count,Dock.Right);
            line.Children.Add(count);
            var itemName=Label(group.Key.Length==0 ? "Unnamed item" : group.Key,Ink,12);
            itemName.TextWrapping=TextWrapping.Wrap;
            line.Children.Add(itemName);
            summary.Children.Add(line);
        }
        string scope=Bool(cargo,"Loading")==true ? "Partial totals" :
            Bool(cargo,"Shared")==true ? "Accessible inventories" : "All inventories";
        var totalRow=new Expander { Header=Label($"SHIP TOTALS  ·  {scope}",Accent,12),
            Content=summary,IsExpanded=!settings.CargoTotalsCollapsed,Foreground=Ink,Margin=new Thickness(0,3,0,5) };
        WindowChrome.SetIsHitTestVisibleInChrome(totalRow,true);
        totalRow.Expanded+=(_,_)=>{ settings.CargoTotalsCollapsed=false; changed(); };
        totalRow.Collapsed+=(_,_)=>{ settings.CargoTotalsCollapsed=true; changed(); };
        body.Children.Add(totalRow);
        Add(body,"CONTAINERS",Muted,11);
        var shown = 0;
        foreach (var container in containers)
        {
            var kind = String(container,"Kind");
            if (!CargoKinds.Contains(kind)) kind = "Other";
            if (settings.HiddenCargoKinds.Contains(kind)) continue;
            shown++;
            var contents = new StackPanel();
            var name = String(container,"Name");
            var location = String(container,"Location");
            var filled = OptionalNumber(container,"Used");
            var limit = OptionalNumber(container,"Capacity");
            var outOfTotals = Bool(container,"InTotals") == false;
            var reading = filled != null && limit is > 0
                ? $"{Quantity(filled.Value)} / {Quantity(limit.Value)}  ·  {Percent(filled.Value,limit.Value):N0}% full"
                : "Fill reading unavailable";
            if (outOfTotals) reading += "  ·  Outside bulk total";

            var label = new StackPanel();
            Add(label,name,Ink,13);
            Add(label,reading,Muted,11);
            var items = Items(Member(container,"Items")).ToArray();
            if (items.Length == 0) Add(contents,"Empty",Muted,12);
            foreach (var item in items)
                Add(contents,$"{Number(item,"Amount"):N2}  {String(item,"Name")}",Accent,12);
            body.Children.Add(SavedExpander($"Cargo/{identity}/{location}",label,contents));
        }
        if (shown == 0)
            Add(body,containers.Length == 0 ? "No inventories on this grid" : "No inventories match the filters",Muted);
        return StatePanel("Cargo",header,body);
    }

    internal static string SpeedLimiterText(JsonElement? frame) => Member(frame,"SpeedLimitEnabled")?.ValueKind switch
    {
        JsonValueKind.True => "Speed Limiter: Enabled",
        JsonValueKind.False => "Speed Limiter: Disabled",
        _ => "Speed Limiter: Unavailable"
    };

    private UIElement Systems(JsonElement snapshot)
    {
        var body = new StackPanel();
        var units = MfdUnits.For(snapshot);
        var details = Member(snapshot,"Details");
        var flight = Member(details,"Flight");
        Add(body,$"Ship mass  {(OptionalNumber(flight,"MassKg") is double mass ? units.Mass(mass) : "N/A")}",Ink);
        Add(body,SpeedLimiterText(snapshot),Accent);
        Add(body,$"Local gravity  {Reading(OptionalNumber(flight,"GravityG"),"g","N2")}",Ink);
        Add(body,$"Estimated stopping distance  {(OptionalNumber(flight,"StopMeters") is double stopping ? units.Distance(stopping) : "N/A")}",Ink);
        var statusText = String(flight,"Status");
        var statusBrush = statusText switch
        {
            "Mass OK" => Ok,
            "Insufficient Lift" => Amber,
            var text when text.StartsWith("WARNING:",StringComparison.Ordinal) => Red,
            _ => Muted
        };
        var margin = OptionalNumber(flight,"LiftMarginPercent");
        var statusLine = statusText.Length == 0 || statusText == "N/A" ? "Lift check  N/A" : statusText;
        if (margin.HasValue) statusLine += $"  ·  Lift margin {margin.Value:+0.#;-0.#;0}%";
        var statusLabel = Label(statusLine,statusBrush,13);
        if (statusBrush == Red) statusLabel.FontWeight = FontWeights.Bold;
        body.Children.Add(statusLabel);
        if (Bool(flight,"ActiveGridMassOnly") == true && OptionalNumber(flight,"MassKg") != null)
            Add(body,"Estimate uses active-grid mass",Muted,11);

        var systems = Items(Member(snapshot,"Systems")).ToArray();
        var levels=new System.Windows.Controls.Primitives.UniformGrid {Columns=2};
        levels.SizeChanged+=(_,e)=>
        {
            if(e.WidthChanged) levels.Columns=e.NewSize.Width<330 ? 1 : 2;
        };
        foreach (var status in systems)
        {
            var name = String(status,"Name");
            var detail=String(status,"Detail");
            var percent=OptionalNumber(status,"Percent");
            if(percent!=null && detail.IndexOf('%') is int split && split>0 &&
                double.TryParse(detail[..split],out _)) detail=detail[(split+1)..].Trim(' ','·');
            ResourceTile(levels,name,detail,percent,
                name is "Battery" or "Hydrogen" ? TimeToEmpty(Member(details,name)) : null);
        }
        // Use a cargo total only if supplied. Opening Systems must not start an inventory feed.
        var cargo=Member(snapshot,"Cargo");
        if(!systems.Any(x=>String(x,"Name")=="Cargo") && String(cargo,"Status").Length==0 &&
           OptionalNumber(cargo,"Used") is double used && OptionalNumber(cargo,"Capacity") is double capacity && capacity>0)
            ResourceTile(levels,"Cargo",units.Mass(used)+" / "+units.Mass(capacity),Percent(used,capacity));
        if (levels.Children.Count>0) body.Children.Insert(0,levels);
        foreach (var resource in new[] { "Battery", "Hydrogen" })
        {
            if (systems.Any(entry => String(entry,"Name") == resource)) continue;
            Add(body,resource,Ink);
            Add(body,TimeToEmpty(Member(details,resource)),Muted,12);
        }
        var mechanisms = Items(Member(details,"Mechanisms")).ToArray();
        foreach (var group in SystemGroups)
        {
            var members = mechanisms.Where(component => String(component,"Category").Equals(group,StringComparison.OrdinalIgnoreCase)).ToArray();
            if (members.Length == 0)
            {
                Add(body,$"{group}  {(Member(details,"Mechanisms") == null ? "N/A" : "None fitted")}",Muted,12);
                continue;
            }
            var rows = new StackPanel();
            foreach (var item in members)
            {
                var value = String(item,"Value");
                var itemState = String(item,"State");
                Add(rows,String(item,"Name"),Ink);
                Add(rows,string.Join("  ·  ",new[] { value, itemState }.Where(text => text.Length > 0)),Muted,12);
            }
            body.Children.Add(SavedExpander($"Systems/{GridIdentity(snapshot)}/{group}",Label($"{group}  ({members.Length})",Ink,13),rows));
        }

        var thrust = Items(Member(snapshot,"Thrust")).ToArray();
        if (thrust.Length < 6) Add(body,"Directional thrust unavailable",Muted);
        else
        {
            Add(body,"AVAILABLE THRUST BY GRID AXIS",Accent,12);
            string[] names = ["RIGHT","LEFT","UP","DOWN","BACK","FORWARD"];
            for (var i=0;i<names.Length;i++)
            {
                var reading = thrust[i].ValueKind == JsonValueKind.Number && thrust[i].TryGetDouble(out var force) && double.IsFinite(force)
                    ? $"{force/1000:N1} kN" : "Unavailable";
                Add(body,$"{names[i]}  {reading}",Ink);
            }
        }
        return StatePanel("Systems","SYSTEMS / POWER & FLIGHT",body);
    }

    private JsonElement? CombatTarget(JsonElement snapshot)
    {
        if (settings.TargetReadout == "Off") return null;
        var scan = Member(Member(snapshot, "Radar"), "CombatScan");
        var ranked = Member(scan, settings.TargetReadout == "Ship Forward" ? "ShipForward" : "Crosshair");
        return OptionalNumber(ranked, "Angle") is double angle && angle <= settings.TargetAngle / 2d
            ? Member(ranked, "Grid") : null;
    }

    private string CombatScanStatus(JsonElement snapshot)
    {
        if (settings.TargetReadout == "Off") return "";
        var scan = Member(Member(snapshot, "Radar"), "CombatScan");
        if (scan is null) return "Target telemetry unavailable";
        return settings.TargetReadout == "Crosshair" && Bool(scan, "CrosshairAvailable") != true
            ? "Crosshair view unavailable" : "No grid in scan";
    }

    private bool IsNewCombat(JsonElement snapshot)
    {
        var target = CombatTarget(snapshot);
        var details = Member(snapshot, "Details");
        var key = JsonSerializer.Serialize(new
        {
            Page = "Combat", Units = MfdUnits.For(snapshot), settings.TargetReadout, settings.TargetAngle,
            Status = CombatScanStatus(snapshot), Name = String(target, "Name"),
            Length = OptionalNumber(target, "LengthMeters"), Static = Bool(target, "Static"),
            Distance = Math.Round(OptionalNumber(target, "DistanceMeters") ?? -1, 1),
            Speed = Math.Round(OptionalNumber(target, "SpeedMetersPerSecond") ?? -1, 1),
            Pilots = Member(target, "PlayerNames"), Weapons = Member(details, "Weapons"),
            Inventory = String(details, "InventoryStatus")
        });
        if (lastPageKey == key) return false;
        lastPageKey = key;
        return true;
    }

    private UIElement Combat(JsonElement snapshot)
    {
        var body = new StackPanel();
        var targetHeader = new StackPanel();
        Add(targetHeader, "TARGETED GRID", Accent, 13);
        var controls = new WrapPanel();
        var mode = new Button { Content = settings.TargetReadout == "Off" ? "Target Readout · Off" : $"{settings.TargetReadout} · {settings.TargetAngle}°",
            ToolTip = "Cycle Target Readout" };
        mode.Click += (_, _) => CycleTargetReadout();
        controls.Children.Add(mode);
        if (settings.TargetReadout != "Off")
        {
            var narrower = new Button { Content = "−", ToolTip = "Narrow Target Scan", IsEnabled = settings.TargetAngle > 5 };
            var wider = new Button { Content = "+", ToolTip = "Widen Target Scan", IsEnabled = settings.TargetAngle < 45 };
            narrower.Click += (_, _) => ChangeTargetAngle(-5);
            wider.Click += (_, _) => ChangeTargetAngle(5);
            controls.Children.Add(narrower);
            controls.Children.Add(wider);
        }
        targetHeader.Children.Add(controls);
        var target = CombatTarget(snapshot);
        if (target != null)
        {
            var units = MfdUnits.For(snapshot);
            Add(targetHeader, String(target,"Name") is { Length: > 0 } name ? name : "Unnamed grid", Ink);
            var length = OptionalNumber(target,"LengthMeters");
            var speed = OptionalNumber(target,"SpeedMetersPerSecond");
            var distance = OptionalNumber(target,"DistanceMeters");
            Add(targetHeader, $"Size  {ContactClass(length, Bool(target,"Static"))}  ·  {(length.HasValue ? units.Distance(length.Value) : "N/A")}", Muted, 12);
            Add(targetHeader, $"Distance  {(distance.HasValue ? units.Distance(distance.Value) : "N/A")}  ·  Speed  {(speed.HasValue ? units.Speed(speed.Value) : "N/A")}", Muted, 12);
            var pilots = Items(Member(target,"PlayerNames")).Select(item => item.GetString()).Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
            if (pilots.Length > 0)
            {
                var pilotRows = new StackPanel();
                foreach (var pilot in pilots) Add(pilotRows, pilot!, Ink, 12);
                body.Children.Add(SavedExpander("Combat/TargetPilots", Label($"Target Pilots ({pilots.Length})", Ink, 13), pilotRows));
            }
        }
        else if (settings.TargetReadout != "Off") Add(targetHeader, CombatScanStatus(snapshot), Muted);
        var details = Member(snapshot,"Details");
        var weaponRows = new StackPanel();
        var inventoryStatus = String(details,"InventoryStatus");
        if (inventoryStatus.Length != 0) Add(weaponRows,inventoryStatus,Muted,12);
        var weaponData = Member(details,"Weapons");
        var weapons = Items(weaponData).ToArray();
        if (weapons.Length == 0 && inventoryStatus.Length == 0)
            Add(weaponRows,weaponData == null ? "Weapon telemetry unavailable" : "No weapons on this grid",Muted);
        foreach (var weapon in weapons)
        {
            var loaded = OptionalNumber(weapon,"LoadedAmmo");
            var reserve = OptionalNumber(weapon,"ReserveAmmo");
            var connected = OptionalNumber(weapon,"ConnectedCargoAmmo");
            var firing = Bool(weapon,"Firing");
            var depleted = loaded == 0 && reserve == 0;
            var label = String(weapon,"Name");
            var detail = firing == true ? "  (Firing)" : depleted ? "  (Ammo Depleted)" : "";
            Add(weaponRows,label+detail,firing == true ? Red : depleted ? AmmoOrange : Brushes.White);
            Add(weaponRows,$"Loaded Ammo  {Count(loaded)}  ·  Reserve Ammo  {Count(reserve)}  ·  Connected Cargo Ammo  {Count(connected)}",Muted,12);
        }
        body.Children.Add(SavedExpander("Combat/Weapons", Label("Weapons", Ink, 13), weaponRows));
        return StatePanel("Combat",targetHeader,body);
    }

    private static string ContactClass(double? meters, bool? isStatic)
    {
        string size = meters is > 0 and var length ? length < 26 ? "Small" : length < 90 ? "Medium" : "Large" : "";
        var type = isStatic switch { true => "St", false => "Sh", _ => "" };
        return size.Length != 0 && type.Length != 0 ? $"{size}-{type}" : size.Length != 0 ? size : type.Length != 0 ? type : "N/A";
    }

    private UIElement ConnectedGrids(JsonElement snapshot)
    {
        var body = new StackPanel();
        var connected = Member(snapshot,"Connected");
        var units = MfdUnits.For(snapshot);
        var state = String(connected,"Status");
        var grids = Items(Member(connected,"Grids")).ToArray();
        if (state.Length > 0) Add(body,state,Muted);
        else if (grids.Length == 0) Add(body,connected == null ? "Connection telemetry unavailable" : "No grids joined by locked connectors",Muted);
        foreach (var grid in grids)
        {
            var rows = new StackPanel();
            var name = String(grid,"Name");
            var length = OptionalNumber(grid,"ExtentMeters");
            var used = OptionalNumber(grid,"Used");
            var capacity = OptionalNumber(grid,"Capacity");
            var owner = String(grid,"Ownership");
            var type = Bool(grid,"IsStatic");
            Add(rows,$"Grid  {ContactClass(length,type)}  ·  {(length.HasValue ? units.Distance(length.Value) : "N/A")}",Ink);
            Add(rows,$"Owner  {(owner.Length > 0 ? owner : "N/A")}",Ink);
            Add(rows,$"Bulk cargo  {(used.HasValue && capacity.HasValue ? units.Mass(used.Value) + " / " + units.Mass(capacity.Value) : "N/A")}",Ink);
            if (used.HasValue && capacity is > 0) AddBar(rows,Percent(used.Value,capacity.Value));
            foreach (var resource in new[] { "Power", "Oxygen", "Hydrogen" })
            {
                var flow = String(grid,resource);
                Add(rows,$"{resource}  {(flow.Length > 0 ? flow : "N/A")}",Ink);
            }
            foreach(var link in Items(Member(grid,"Links")))
                Add(rows, $"{String(link,"LocalName")}  ↔  {String(link,"RemoteName")}",Muted,11);
            body.Children.Add(SavedExpander($"Connected/{GridIdentity(snapshot)}/{String(grid,"Id")}",
                Label(name.Length == 0 ? "Unnamed grid" : name,Ink,13),rows));
        }
        return StatePanel("Connected Grids","CONNECTED GRIDS / LOCKED CONNECTORS",body);
    }

    private UIElement Mining(JsonElement snapshot)
    {
        var header = new StackPanel();
        var body = new StackPanel();
        var cargo = Member(snapshot,"Cargo");
        var ore = Member(cargo,"Ore");
        var units = MfdUnits.For(snapshot);
        var capacity = Number(cargo,"Capacity");
        var used = Number(cargo,"Used");
        var cargoStatus = String(cargo,"Status");
        Add(header,"MINING / CARGO",Accent,14);
        if (capacity > 0 && cargoStatus.Length == 0)
        {
            var fill = Percent(used,capacity);
            AddBar(header,fill);
            Add(header,$"{units.Mass(used)} / {units.Mass(capacity)} · {fill:N0}% full",Muted,12);
        }
        else Add(header,cargo == null ? "Cargo telemetry unavailable" :
            cargoStatus.Length > 0 ? cargoStatus : "No bulk cargo capacity",Muted,12);

        var totals = Items(ore).ToArray();
        if (totals.Length == 0)
            Add(body,ore?.ValueKind == JsonValueKind.Array ? "No ore on this grid" : "Ore totals unavailable",Muted,12);
        foreach (var item in totals)
            Add(body,$"{String(item,"Name")}  {units.Mass(Number(item,"Amount"))}",Ink,12);

        Add(body,"DRILLS",Accent,14);
        var drillData = Member(Member(snapshot,"Details"),"Drills");
        var drills = Items(drillData).ToArray();
        if (drills.Length == 0)
            Add(body,drillData == null ? "Drill telemetry unavailable" : "No drills on this grid",Muted);
        foreach (var drill in drills)
        {
            var running = Bool(drill,"Running");
            var collecting = Bool(drill,"Collecting");
            var status = (running,collecting) switch
            {
                (true,true) => "Collecting",
                (true,false) => "Not Collecting",
                (true,null) => "Collection N/A",
                (false,_) => "Idle",
                _ => "State N/A"
            };
            Add(body,$"{String(drill,"Name")}  ({status})",running == true ? Red : Brushes.White);
        }
        return StatePanel("Mining",header,body);
    }

    private Expander SavedExpander(string key, UIElement label, StackPanel contents)
    {
        contents.Margin = new Thickness(18,2,0,7);
        var expander = new Expander
        {
            Foreground=Ink, Header=label, Content=contents, IsExpanded=settings.ExpandedRows.Contains(key),
            Margin=new Thickness(0,2,0,2)
        };
        WindowChrome.SetIsHitTestVisibleInChrome(expander,true);
        expander.Expanded += (_,e) =>
        {
            if (ReferenceEquals(e.OriginalSource,expander) && settings.ExpandedRows.Add(key)) changed();
        };
        expander.Collapsed += (_,e) =>
        {
            if (ReferenceEquals(e.OriginalSource,expander) && settings.ExpandedRows.Remove(key)) changed();
        };
        return expander;
    }

    private UIElement StatePanel(string page, string title, StackPanel body) =>
        StatePanel(page,DisplayHeading(title),body);

    private UIElement StatePanel(string page, UIElement? header, StackPanel body)
    {
        var panel = new DockPanel { LastChildFill=true, Margin=new Thickness(5,0,5,2) };
        if (header!=null)
        {
            DockPanel.SetDock(header,Dock.Top);
            panel.Children.Add(header);
        }
        var scroll = new ScrollViewer { Content=body, VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        panel.Children.Add(scroll);
        var offset = settings.PageScrollOffsets.GetValueOrDefault(page);
        bool restored = offset <= 0;
        scroll.Loaded += (_,_) =>
        {
            if (!restored)
            {
                scroll.ScrollToVerticalOffset(offset);
                // Apply the offset before recording subsequent user scrolling.
                scroll.Dispatcher.BeginInvoke(new Action(() => restored=true),System.Windows.Threading.DispatcherPriority.Background);
            }
        };
        scroll.ScrollChanged += (_,e) =>
        {
            if (!restored || e.VerticalChange == 0 || !ReferenceEquals(pageContent.Content,panel)) return;
            if (Math.Abs(settings.PageScrollOffsets.GetValueOrDefault(page)-e.VerticalOffset) < 0.1) return;
            settings.PageScrollOffsets[page] = e.VerticalOffset;
            changed();
        };
        return panel;
    }

    internal static void CheckDetailPanels()
    {
        const string fixture = """
            {
              "GridId":"fixture-grid","Ship":"Fixture tug",
              "Cargo":{"Shared":true,"Used":20,"Capacity":80,"Ore":[{"Name":"Iron","Amount":4}],"Containers":[
                {"Name":"Seat locker","Location":"2, 2, 3 / 1","Kind":"Personal","InTotals":false,"Used":1,"Capacity":2,"Items":[{"Name":"Iron","Amount":1.25},{"Name":"Steel plate","Amount":2}]},
                {"Name":"Bulk cargo","Location":"1, 2, 3 / 1","Kind":"Cargo","InTotals":true,"Used":20,"Capacity":80,"Items":[{"Name":"Iron","Amount":4}]}
              ]},
              "Systems":[{"Name":"Battery","Detail":"75%","Percent":75},{"Name":"Grid antennas","Detail":"On (2)"},{"Name":"Dampeners","Detail":"Relative"}],
              "Radar":{"CombatScan":{"CrosshairAvailable":true,"Crosshair":{"Angle":8,"Grid":{"Name":"Test station","LengthMeters":90,"Static":true,"DistanceMeters":500,"SpeedMetersPerSecond":12}}}},
              "Connected":{"Status":"","Grids":[{"Id":"dock","Name":"Test station","ExtentMeters":90,"IsStatic":true,"Ownership":"Fixture owner",
                "Used":15,"Capacity":42,"Power":"Pushing to ship","Oxygen":"Idle","Hydrogen":"N/A","Links":[{"LocalName":"Dock A","RemoteName":"Dock B"}]}]},
              "Details":{
                "Flight":{"MassKg":125,"GravityG":1,"StopMeters":35,"Status":"Mass OK","LiftMarginPercent":20},
                "Battery":{"TimeToEmptySeconds":125},
                "Mechanisms":[{"Id":"rotor","Name":"Test rotor","Category":"Rotors","Value":"45°","State":"Locked"}],
                "Weapons":[{"Id":"gun","Name":"Test gun","LoadedAmmo":0,"ReserveAmmo":0,"Firing":false}],
                "Drills":[{"Id":"drill","Name":"Test drill","Running":true,"Collecting":true}]
              }
            }
            """;
        using var document = JsonDocument.Parse(fixture);
        var snapshot = document.RootElement;
        var state = new MfdDisplaySettings();
        var window = new MfdDisplayWindow(1,state,() => { });
        try
        {
            var cargo = (DockPanel)window.Cargo(snapshot);
            static Expander CheckTotals(DockPanel view)
            {
                var totals=CargoRows(view)[0];
                var lines=((StackPanel)totals.Content).Children.OfType<DockPanel>().ToArray();
                if (lines.Length!=2 || ((TextBlock)lines[0].Children[0]).Text!=$"{5.25:N2}" ||
                    ((TextBlock)lines[0].Children[1]).Text!="Iron" || ((TextBlock)lines[1].Children[0]).Text!=$"{2:N2}")
                    throw new InvalidOperationException("Ship totals must combine all inventories once, independent of filters.");
                return totals;
            }
            var summary=CheckTotals(cargo);
            if (!summary.IsExpanded) throw new InvalidOperationException("Cargo totals should open by default.");
            summary.IsExpanded=false;
            var inventory = CargoRows(cargo)[1..];
            if (inventory.Length != 2 || inventory.Any(row => row.IsExpanded) ||
                ((TextBlock)((StackPanel)inventory[0].Header).Children[0]).Text != "Bulk cargo")
                throw new InvalidOperationException("Cargo inventories must be collapsed on first display.");
            inventory[0].IsExpanded = true;
            state.HiddenCargoKinds.Add("Personal");
            var restored = JsonSerializer.Deserialize<MfdDisplaySettings>(JsonSerializer.Serialize(state))!;
            var reopened = new MfdDisplayWindow(1,restored,() => { });
            try
            {
                var filtered = (DockPanel)reopened.Cargo(snapshot);
                var header = (StackPanel)filtered.Children[0];
                if (CheckTotals(filtered).IsExpanded) throw new InvalidOperationException("Cargo summary preference was lost.");
                var rows = CargoRows(filtered)[1..];
                if (rows.Length != 1 || !rows[0].IsExpanded ||
                    (header.Children[0] as TextBlock)?.Text != "CARGO / 25% FULL")
                    throw new InvalidOperationException("Cargo visibility or expansion was lost, or modified the bulk total.");
            }
            finally { reopened.Close(); }
            var systems = (DockPanel)window.Systems(snapshot);
            if (!CargoRows(systems).Any(row => ((TextBlock)row.Header).Text == "Rotors  (1)"))
                throw new InvalidOperationException("Systems did not expose the supplied rotor.");
            var combatHeader = (StackPanel)((DockPanel)window.Combat(snapshot)).Children[0];
            if (combatHeader.Children[0] is not TextBlock { Text: "TARGETED GRID" } ||
                !combatHeader.Children.OfType<TextBlock>().Any(label => label.Text.Contains("Large-St", StringComparison.Ordinal)))
                throw new InvalidOperationException("Combat did not show the crosshair contact and its size.");
            var docked = CargoRows((DockPanel)window.ConnectedGrids(snapshot));
            if (docked is not [ { IsExpanded: false, Header: TextBlock { Text: "Test station" } } ] ||
                docked[0].Content is not StackPanel dockRows ||
                !dockRows.Children.OfType<TextBlock>().Any(label => label.Text == "Hydrogen  N/A"))
                throw new InvalidOperationException("Locked connector details did not render independently.");
            if (new MfdUnits("MilesPerHour","Meters","Kilograms").Speed(10) != (22.369362920544).ToString("N1") + " mph" ||
                new MfdUnits("KilometersPerHour","Meters","Kilograms").Speed(10) != (36d).ToString("N1") + " km/h")
                throw new InvalidOperationException("MFD speed unit conversion was incorrect.");
            var combat = (StackPanel)((ScrollViewer)((DockPanel)window.Combat(snapshot)).Children[1]).Content;
            if (combat.Children[0] is not Expander { IsExpanded: false, Header: TextBlock { Text: "Weapons" }, Content: StackPanel weaponDetails } ||
                !((TextBlock)weaponDetails.Children[0]).Text.Contains("Ammo Depleted",StringComparison.Ordinal) ||
                !((TextBlock)weaponDetails.Children[1]).Text.Contains("Connected Cargo Ammo  N/A",StringComparison.Ordinal))
                throw new InvalidOperationException("Combat did not distinguish depletion from unavailable cargo data.");
            var mining = (StackPanel)((ScrollViewer)((DockPanel)window.Mining(snapshot)).Children[1]).Content;
            if (!((TextBlock)mining.Children[0]).Text.StartsWith("Iron", StringComparison.Ordinal) ||
                ((TextBlock)mining.Children[2]).Text != "Test drill  (Collecting)")
                throw new InvalidOperationException("Mining did not display ore totals above the supplied collection state.");
        }
        finally { window.Close(); }

        static Expander[] CargoRows(DockPanel panel) =>
            ((StackPanel)((ScrollViewer)panel.Children[1]).Content).Children.OfType<Expander>().ToArray();
    }

    internal static bool? Bool(JsonElement? value,string key) => Member(value,key)?.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    private static string GridIdentity(JsonElement snapshot)
    {
        var id = String(snapshot,"GridId");
        return id.Length != 0 ? id : String(snapshot,"Ship");
    }

    private static string Count(double? value) => value is { } count ? $"{count:N0}" : "N/A";
    private static string Reading(double? value,string unit,string format="N1") =>
        value is { } reading ? $"{reading.ToString(format)} {unit}" : "N/A";

    private static string TimeToEmpty(JsonElement? data)
    {
        if (OptionalNumber(data,"TimeToEmptySeconds") is { } seconds && seconds >= 0)
        {
            if (seconds >= 360000) return "Estimated time to empty  100+ h";
            var time = TimeSpan.FromSeconds(seconds);
            return time.TotalHours >= 1
                ? $"Estimated time to empty  {(int)time.TotalHours} h {time.Minutes} min"
                : $"Estimated time to empty  {time.Minutes} min {time.Seconds} s";
        }
        var state = String(data,"State");
        return $"Estimated time to empty  {(state.Length != 0 ? state : "N/A")}";
    }
}
