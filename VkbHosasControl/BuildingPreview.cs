using System.IO;
using Ocs.Toolbars;

namespace VkbHosasControl;

internal static class BuildingPreview
{
    // Offline examples only. Live panels resolve every slot from the running
    // game's ToolbarTile, independently of this list and of the Steam folder.
    private static readonly Lazy<BuildingTile[][]> Preview=new(Create);
    internal static BuildingTile[][] Rows=>Preview.Value;

    private static BuildingTile[][] Create()
    {
        string[] pages=[
            "AreaWelder_Icon|Area welder;Drill350_Icon|Drill;Grinder350_Icon|Grinder;Welder350_Icon|Welder;FighterCockpit300_Icon|Cockpit;ControlSeat_250_Icon|Control seat;Gyroscope250_Icon|Gyroscope;LandingGear100_Icon|Landing gear;Connector_150_Icon|Connector",
            Armor("Light"), Armor("Heavy"),
            "WindowFlat250|Flat window;WindowSlope250|Sloped window;WindowCorner250|Corner;WindowCurved250|Curved;WindowTriangleSide250|Triangle;WindowRoundFace250|Round;NarrowSlidingDoor|Sliding door;CatwalkSquareBase_250_Icon|Catwalk;GratedWideStair350_Icon|Stairs",
            "LargeConveyorStraight_Icon|Conveyor;LargeConveyorCurve_Icon|Elbow;LargeConveyorJunctionCross_Icon|Cross;LargeConveyorJunctionT_Icon|T-junction;LargeConveyorJunctionNode_Icon|Junction;ConveyorSorter150Icon|Sorter;CargoContainer250|Cargo;Assembler_500|Assembler;Refinery750|Refinery",
            "Battery50_Icon|Battery S;Battery250_Icon|Battery L;SolarPanel500_Icon|Solar panel;WindTurbine_Icon|Wind turbine;Reactor250_Icon|Reactor;HydrogenTank500_Icon|H₂ tank;OxygenTank150_Icon_200|O₂ tank;LargeGravityGenerator_Icon|Gravity;MedBay500_Icon|Medical room",
            "AtmosphericThruster250_Icon|Atmospheric;IonThruster500_Icon|Ion thruster;HydrogenThruster250_Icon|H₂ thruster;Piston500_Icon|Piston;Hinge_250_Icon|Hinge;Rotor250_Icon|Rotor;Magneticplate250_Icon|Magnetic plate;Connector_50_Icon|Connector;Antenna150_Icon|Antenna",
            "LCD250_Icon|LCD;WideLCD300_Icon|Wide LCD;CornerLCD250_Icon|Corner LCD;LightPanel150_Icon|Light panel;EventController100_Icon|Event control;ControlPanel25_Icon|Controls;Kitchen250_Icon|Kitchen;Bed200_Icon|Bed;Crate_100_Icon|Crate",
            "Pistol_Icon|Pistol;RifleIronSight_Icon|Rifle;RocketLauncher_Icon|Launcher;FlashGrenade_Icon_200|Flash grenade;FragGrenade_Icon_200|Grenade;;;;"
        ];
        var names=pages.SelectMany(s=>s.Split(';')).Select(s=>s.Split('|')[0]).Append("FreeHands").ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string root=Path.GetFullPath(Path.Combine(Installation.GameFolder(),"..","GameData","Vanilla","Content"));
            foreach (var dir in new[]{"Armors","Blocks","CharacterTools","UI"})
            {
                var folder=Path.Combine(root,dir);
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.EnumerateFiles(folder,"*.png",SearchOption.AllDirectories))
                {
                    string name=Path.GetFileNameWithoutExtension(file);
                    if (names.Contains(name)) files.TryAdd(name,file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Xml.XmlException) { /* Label-only preview without SE2. */ }
        return pages.Select(p=>p.Split(';').Append("FreeHands|Free hands").Select(item=>{
            if (item.Length==0) return new BuildingTile("",null,[],true);
            var parts=item.Split('|');
            var icon=files.GetValueOrDefault(parts[0]);
            if (parts[0].StartsWith("Armor",StringComparison.Ordinal))
            {
                // Illustrate the hold gesture offline. Live choices come only from SE2.
                var choices=new[]{"0.25 m","0.5 m","2.5 m"}.Select(size=>
                    new BuildingVariant(Guid.NewGuid(),parts[1],icon,size)).ToArray();
                return new BuildingTile(parts[1],icon,[],false,choices,choices[2].Id);
            }
            return new BuildingTile(parts[1],icon,[],false);
        }).ToArray()).ToArray();

        static string Armor(string kind)=>string.Join(";",new[] {"Cube|block","Slope|slope","Corner|corner","InvertedCorner|inverted",
            "Half|half","HalfSlope|half slope","RoundSlope|round","RoundCorner|round corner","Slope2x1x1Tip|long slope"}
            .Select(pair=>pair.Split('|')).Select(parts=>$"Armor{parts[0]}{kind}|{kind} {parts[1]}"));
    }
}
