using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace VkbHosasControl;

internal enum ImportGame { StarCitizen, EliteDangerous }
internal sealed record SourceScheme(string Name,string Path);
internal sealed record ImportAssignment(string Target,string Press);
internal sealed record ImportInput(string Device,string Key,bool Axis,string Label,string Slot,string Positive,ImportAssignment[] Assignments)
{
    public string Summary => $"{Device} / {Key}  →  {string.Join(" + ",Assignments.Select(item =>
        GameActions.Display(item.Target) + (item.Press=="Double" ? " (double press)" : "")))}";
}
internal sealed record ImportPreview(ImportInput[] Inputs,int Skipped);

internal static class BindingImporter
{
    private sealed record Rule(string Target,string Label,string Slot="left",string Positive="");
    private sealed record Candidate(string Device,string Key,bool Axis,string Press,Rule Rule);

    public static string DefaultFolder(ImportGame game)
    {
        if (game==ImportGame.EliteDangerous)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Frontier Developments","Elite Dangerous","Options","Bindings");
        const string mappings = @"Roberts Space Industries\StarCitizen\LIVE\USER\Client\0\Controls\Mappings";
        var standard=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),mappings);
        if (Directory.Exists(standard)) return standard;
        return DriveInfo.GetDrives().Where(drive => drive.DriveType==DriveType.Fixed)
            .Select(drive=>Path.Combine(drive.RootDirectory.FullName,"Program Files",mappings))
            .FirstOrDefault(Directory.Exists) ?? standard;
    }

    private static XmlReader ReadXml(string path) =>
        XmlReader.Create(path,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8_000_000 });

    public static SourceScheme[] Schemes(ImportGame game,string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var files=Directory.EnumerateFiles(folder,game==ImportGame.StarCitizen ? "*.xml" : "*.binds");
        var schemes=new List<SourceScheme>();
        foreach(var path in files)
            try
            {
                using var reader=ReadXml(path);
                reader.MoveToContent();
                if (reader.LocalName != (game==ImportGame.StarCitizen ? "ActionMaps" : "Root")) continue;
                var name=reader.GetAttribute(game==ImportGame.StarCitizen ? "profileName" : "PresetName");
                schemes.Add(new(string.IsNullOrWhiteSpace(name) ? Path.GetFileName(path) : $"{name}  ({Path.GetFileName(path)})",path));
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { }
        return schemes.OrderBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static ImportPreview Read(ImportGame game,string path)
    {
        using var reader=ReadXml(path);
        var root=XDocument.Load(reader).Root ?? throw new InvalidDataException("The binding file is empty.");
        if (root.Name.LocalName != (game==ImportGame.StarCitizen ? "ActionMaps" : "Root"))
            throw new InvalidDataException("This file is not a binding scheme for the selected game.");
        var candidates=new List<Candidate>();
        var skipped=0;
        if (game==ImportGame.StarCitizen)
        {
            var products=root.Elements("options").Where(e=>(string?)e.Attribute("type")=="joystick")
                .GroupBy(e=>(string?)e.Attribute("instance") ?? "").ToDictionary(g=>g.Key,g=>((string?)g.First().Attribute("Product") ?? "").Split('{')[0].Trim());
            foreach(var map in root.Elements("actionmap"))
                foreach(var action in map.Elements("action"))
                    foreach(var binding in action.Elements("rebind"))
                    {
                        var input=((string?)binding.Attribute("input"))?.Trim() ?? "";
                        var separator=input.IndexOf('_');
                        if (separator<3 || separator==input.Length-1 || !input.StartsWith("js",StringComparison.OrdinalIgnoreCase) ||
                            !int.TryParse(input.AsSpan(2,separator-2),out _)) continue;
                        var key=input[(separator+1)..];
                        var number=input[2..separator];
                        var name=$"Joystick {number}";
                        if (products.TryGetValue(number,out var product) && !string.IsNullOrWhiteSpace(product)) name+=" · "+product;
                        if (!StarRules.TryGetValue($"{(string?)map.Attribute("name")}/{(string?)action.Attribute("name")}",out var rule)) { skipped++; continue; }
                        var press=(string?)binding.Attribute("activationMode")=="double_tap" || (string?)binding.Attribute("multiTap")=="2" ? "Double" : "Single";
                        var axis=key is "x" or "y" or "z" or "rotx" or "roty" or "rotz" || key.StartsWith("slider",StringComparison.OrdinalIgnoreCase);
                        if (axis != (rule.Positive.Length>0)) { skipped++; continue; }
                        candidates.Add(new(name,key,axis,press,rule));
                    }
        }
        else
        {
            foreach(var action in root.Elements())
                foreach(var binding in action.Elements().Where(e=>e.Name.LocalName is "Primary" or "Secondary" or "Binding"))
                {
                    var device=(string?)binding.Attribute("Device");
                    var key=(string?)binding.Attribute("Key");
                    if (string.IsNullOrWhiteSpace(device) || string.IsNullOrWhiteSpace(key) ||
                        device is "{NoDevice}" or "Keyboard" or "Mouse") continue;
                    if (binding.Elements("Modifier").Any() || !EliteRules.TryGetValue(action.Name.LocalName,out var rule))
                    { skipped++; continue; }
                    var axis=binding.Name.LocalName=="Binding";
                    if (axis != (rule.Positive.Length>0)) { skipped++; continue; }
                    candidates.Add(new(device,key,axis,"Single",rule));
                }
        }

        var imported=new List<ImportInput>();
        var assignedAxes=new HashSet<string>(StringComparer.Ordinal);
        foreach(var group in candidates.GroupBy(item=>(item.Device,item.Key,item.Axis)))
        {
            var assignments=new List<ImportAssignment>();
            var first=group.First();
            foreach(var candidate in group.DistinctBy(item=>(item.Rule.Target,item.Press)))
            {
                var target=Resolve(candidate.Rule.Target);
                if (target==null || (group.Key.Axis && !assignedAxes.Add(target)) ||
                    (!group.Key.Axis && assignments.Any(item=>item.Press==candidate.Press)))
                { skipped++; continue; }
                if (assignments.Count==0) first=candidate;
                assignments.Add(new(target,candidate.Press));
            }
            if (assignments.Count>0)
                imported.Add(new(first.Device,first.Key,first.Axis,first.Rule.Label,first.Rule.Slot,first.Rule.Positive,assignments.ToArray()));
        }
        return new(imported.ToArray(),skipped);
    }

    internal static void Check()
    {
        var directory=Directory.CreateTempSubdirectory("se2-import-");
        try
        {
            var sc=Path.Combine(directory.FullName,"layout_test_exported.xml");
            File.WriteAllText(sc,"""
                <ActionMaps profileName="Test SC">
                  <options type="joystick" instance="2" Product="Test right {1234}" />
                  <actionmap name="spaceship_movement"><action name="v_yaw"><rebind input="js2_x" /></action></actionmap>
                  <actionmap name="vehicle_driver"><action name="v_yaw"><rebind input="js2_x" /></action></actionmap>
                  <actionmap name="player_input_optical_tracking">
                    <action name="headtrack_enabled"><rebind input="js1_button27" activationMode="double_tap" /></action>
                    <action name="headtrack_recenter_device"><rebind input="js1_button27" /></action>
                  </actionmap>
                </ActionMaps>
                """);
            var elite=Path.Combine(directory.FullName,"Fixture.4.1.binds");
            File.WriteAllText(elite,"""
                <Root PresetName="Test ED">
                  <RollAxisRaw><Binding Device="VKB" Key="Joy_RZAxis" /></RollAxisRaw>
                  <PrimaryFire>
                    <Primary Device="Keyboard" Key="Key_Space" />
                    <Secondary Device="VKB" Key="Joy_1" />
                  </PrimaryFire>
                  <SecondaryFire><Primary Device="VKB" Key="Joy_2"><Modifier Device="VKB" Key="Joy_3" /></Primary></SecondaryFire>
                </Root>
                """);
            var star=Read(ImportGame.StarCitizen,sc);
            var ed=Read(ImportGame.EliteDangerous,elite);
            if (Schemes(ImportGame.StarCitizen,directory.FullName).Length!=1 ||
                Schemes(ImportGame.EliteDangerous,directory.FullName).Length!=1 ||
                star.Inputs.Single(item=>item.Axis).Assignments.Length!=2 ||
                star.Inputs.Single(item=>!item.Axis).Assignments.Count(item=>item.Press=="Double")!=1 ||
                ed.Inputs.Length!=2 || ed.Skipped!=1)
                throw new InvalidDataException("Game binding parsers did not match the import fixtures.");
            var draft=Profile.ForImport(Profile.Empty());
            var axis=star.Inputs.Single(item=>item.Axis);
            draft.StageImport("right",axis);
            var view=new View("right","Imported inputs","",[],Slot:"right");
            var point=draft.ImportedPoints("right").Single();
            if (draft.Data["Axes"] is not System.Text.Json.Nodes.JsonObject {Count:0} || draft.Input(view,point)!=null)
                throw new InvalidDataException("Import published an axis before input detection.");
            var captured=new InputId("right","Axis","Y");
            draft.ConfirmImportedInput(view,point,captured,true);
            draft.Learn(view,point,captured);
            var result=Path.Combine(directory.FullName,"Imported.se2controls");
            draft.Save(result,overwrite:false);
            var saved=Profile.Open(result);
            if (saved.Assignments(captured).Length!=2 || !saved.AxisReverse(captured,"Steering") ||
                saved.ImportedInput(view,point)?.Key!="x")
                throw new InvalidDataException("Imported axis settings did not survive the profile round trip.");
            // Explicit recapture after Forget must restore both functions, including
            // on older files which still have a ConfirmedImports marker.
            saved.Forget(view,point);
            foreach(var action in saved.Assignments(captured)) saved.Assign(captured,action,"Unassigned");
            if (!saved.ConfirmImportedInput(view,point,captured,false) || saved.Assignments(captured).Length!=2)
                throw new InvalidDataException("Re-detecting a forgotten imported axis left a blank assignment.");
            saved.Learn(view,point,captured);
            foreach(var action in saved.Assignments(captured)) saved.Assign(captured,action,"Unassigned");
            if (saved.MatchMissingImports(view with {Alias="right"})!=1 || saved.Assignments(captured).Length!=2 ||
                saved.MatchMissingImports(view with {Alias="right"})!=0)
                throw new InvalidDataException("Repairing a blank import did not restore its actions exactly once.");
            foreach (var scheme in new[]{star,ed})
            {
                var diagram=new View("left","Grip","",[],"left","left");
                var template=Profile.Empty();
                var rows=scheme.Inputs.Select(i=>("left",i)).ToArray();
                var before=Profile.ImportControllers(template,template,rows);
                var originalControls=new List<(Point point,InputId id)>();
                foreach (var item in scheme.Inputs)
                {
                    var id=Profile.SourceControl("left",item) ?? throw new InvalidDataException("Unrecognized fixture control.");
                    var callout=new Point(item.Key,item.Label,0,0,id.Kind);
                    originalControls.Add((callout,id));
                    template.Learn(diagram,callout,id);
                    before.Learn(diagram,callout,id);
                }
                var after=Profile.ImportControllers(template,Profile.ForImport(template),rows);
                var wrong=Profile.ImportControllers(template,template,scheme.Inputs.Select(i=>("right",i)));
                if(wrong.ImportedPoints("right").Any(p=>wrong.Input(view,p)!=null))
                    throw new InvalidDataException("Imported control crossed joystick slots.");
                foreach(var generated in new[]{before,after})
                {
                    generated.Save(result);
                    var read=Profile.Open(result);
                    var importedView=diagram with {Name="Imported inputs"};
                    foreach (var p in read.ImportedPoints("left"))
                    {
                        var source=read.ImportedInput(importedView,p)!;
                        var (callout,id)=originalControls.Single(c=>c.point.Key==source.Key);
                        if(read.Input(diagram,callout)!=id || read.Input(importedView,p)!=id ||
                            source.Assignments.Any(a=>!read.Assignments(id,a.Press).Contains(a.Target) ||
                                !Profile.Functions(id,id.Kind).Contains(GameActions.Display(id.Kind=="Axis" ? a.Target : GameActions.ButtonToken(a.Target)))))
                            throw new InvalidDataException($"Imported {source.Summary} did not reach the action selector in both orders.");
                    }
                }
                if (originalControls.Any(c=>template.Assignments(c.id).Length>0))
                    throw new InvalidDataException("Import modified the current profile.");
            }
        }
        finally { directory.Delete(recursive:true); }
    }

    private static string? Resolve(string token)
    {
        if (!token.StartsWith("game:",StringComparison.Ordinal)) return token;
        return GameActions.Available.FirstOrDefault(item=>item.Name==token[5..])?.Token;
    }

    private static Rule Axis(string target,string positive,string slot="left") => new(target,target,slot,positive);

    private static readonly Dictionary<string,Rule> StarRules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["spaceship_movement/v_strafe_lateral"]=Axis("Strafe","right"),
        ["spaceship_movement/v_strafe_longitudinal"]=Axis("Forward","forward"),
        ["spaceship_movement/v_strafe_vertical"]=Axis("Lift","up"),
        ["spaceship_movement/v_pitch"]=Axis("Pitch","nose up","right"),
        ["spaceship_movement/v_yaw"]=Axis("Yaw","nose right","right"),
        ["spaceship_movement/v_roll"]=Axis("Roll","roll right","right"),
        ["vehicle_driver/v_move"]=Axis("Forward","forward"),
        ["vehicle_driver/v_yaw"]=Axis("Steering","turn right","right"),
        ["spaceship_movement/v_afterburner"]=new("Boost","Afterburner"),
        ["spaceship_movement/v_ifcs_vector_decoupling_toggle"]=new("Dampeners","Decoupled flight"),
        ["spaceship_movement/v_space_brake"]=new("Dampeners","Space brake"),
        ["vehicle_driver/v_brake"]=new("ParkingBrake","Vehicle brake","right"),
        ["lights_controller/v_lights"]=new("Lights","Lights"),
        ["spaceship_view/v_view_cycle_fwd"]=new("game:ToggleCamera","Camera mode","right"),
        ["spaceship_targeting/v_target_lock_selected"]=new("Target","Target selected","right"),
        ["spaceship_weapons/v_weapon_preset_fire_guns0"]=new("game:ShootPrimary","Primary fire","right"),
        ["spaceship_weapons/v_weapon_preset_fire_guns1"]=new("game:ShootSecondary","Secondary fire","right"),
        ["spaceship_view/v_view_zoom_in"]=new("ThirdPersonZoomIn","Zoom in","right"),
        ["spaceship_view/v_view_zoom_out"]=new("ThirdPersonZoomOut","Zoom out","right"),
        ["spectator/spectate_zoom_in"]=new("ThirdPersonZoomIn","Spectator zoom in","right"),
        ["spectator/spectate_zoom_out"]=new("ThirdPersonZoomOut","Spectator zoom out","right"),
        ["player_input_optical_tracking/headtrack_recenter_device"]=new("TobiiRecenter","Head tracking recenter"),
        ["player_input_optical_tracking/headtrack_enabled"]=new("TobiiToggle","Head tracking toggle"),
        ["spaceship_movement/v_toggle_landing_system"]=new("game:ToggleEntityLock","Landing system toggle"),
        ["spaceship_general/v_flightready"]=new("game:ToggleGridPower","Flight ready")
    };

    private static readonly Dictionary<string,Rule> EliteRules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LateralThrustRaw"]=Axis("Strafe","right"),
        ["AheadThrust"]=Axis("Forward","forward"),
        ["VerticalThrustRaw"]=Axis("Lift","up"),
        ["PitchAxisRaw"]=Axis("Pitch","nose up","right"),
        ["YawAxisRaw"]=Axis("Yaw","nose right","right"),
        ["RollAxisRaw"]=Axis("Roll","roll right","right"),
        ["DriveSpeedAxis"]=Axis("Forward","forward"),
        ["SteeringAxis"]=Axis("Steering","turn right","right"),
        ["ThrottleAxis"]=Axis("Forward","forward"),
        ["UseBoostJuice"]=new("Boost","Engine boost"),
        ["ToggleFlightAssist"]=new("Dampeners","Flight assist"),
        ["ToggleDriveAssist"]=new("Dampeners","Drive assist"),
        ["HeadlightsToggle"]=new("Lights","Ship headlights"),
        ["HeadlightsBuggyButton"]=new("Lights","SRV headlights"),
        ["LandingGearToggle"]=new("game:ToggleEntityLock","Landing gear"),
        ["PrimaryFire"]=new("game:ShootPrimary","Primary fire","right"),
        ["SecondaryFire"]=new("game:ShootSecondary","Secondary fire","right"),
        ["SelectTarget"]=new("Target","Target ahead","right"),
        ["SelectTargetAhead"]=new("Target","Target ahead","right"),
        ["HeadLookReset"]=new("TobiiRecenter","Head look reset","right"),
        ["BuggyPrimaryFireButton"]=new("game:ShootPrimary","SRV primary fire","right"),
        ["BuggySecondaryFireButton"]=new("game:ShootSecondary","SRV secondary fire","right"),
        ["ToggleBuggyTurretButton"]=new("game:ToggleCamera","SRV camera mode","right"),
        ["BuggyToggleDriveAssist"]=new("Dampeners","SRV drive assist"),
        ["BuggyHandbrake"]=new("ParkingBrake","SRV handbrake"),
        ["AutoBreakBuggyButton"]=new("ParkingBrake","SRV handbrake"),
        ["PhotoCameraToggle"]=new("game:ToggleCamera","Camera suite","right")
    };
}
