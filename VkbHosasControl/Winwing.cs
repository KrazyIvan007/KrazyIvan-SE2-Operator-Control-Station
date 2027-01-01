using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using SE2VkbHosas;

namespace VkbHosasControl;

// A grip and base normally present one Windows device. Physical names describe the rig,
// never a button number. SimAppPro can change both the number and the kind of inputs.
internal static class Winwing
{
    internal const string Brand="WINWING";
    private static readonly string[] Bases=[
        "Orion joystick base","Orion2 joystick base","Orion2 MFSSB","Super Libra",
        "Cyber Taurus E.B.29 FFB","Cyber Taurus E.B.82 FFB","Cyber Taurus E.D.16 FFB",
        "Other joystick base"];
    private static readonly string[] Levers=[
        "Orion throttle base","Orion2 throttle base","Gemini throttle / collective","Super Taurus throttle",
        "Other throttle / collective base"];
    private static readonly string[] StickGrips=[
        "Base only","NavyAce (F/A-18)","CarrierAce 2.0 (F/A-18)","ViperAce (F-16)",
        "ViperAce EX (F-16EX)","ViperAce EX + Shaker Kit","A3XX","32 Sidestick L 2.0",
        "TM grip + conversion kit","Other / adapter"];
    private static readonly string[] ThrottleGrips=[
        "Base only","NavyAce (F/A-18)","CarrierAce 2.0 (F/A-18)","ViperAce (F-16)",
        "ViperAce EX (F-16EX)","ViperAce 2.0","StrikeAce E (F-15E)","StrikeAce EX (F-15EX)",
        "Black Shark (Ka-50)","Other / adapter"];

    internal static string[] Grips(string? model)=>Bases.Contains(model)?StickGrips:Levers.Contains(model)?ThrottleGrips:[];

    internal static IEnumerable<Model> Models
    {
        get
        {
            static IEnumerable<Model> Family(string type,params string[] names)=>
                names.Select(name=>new Model(Brand,name,type,""));
            return [
                ..Family("Stick",Bases),
                ..Family("Stick","URSA MINOR Fighter / Combat L","URSA MINOR Fighter / Combat R",
                    "URSA MINOR Space L","URSA MINOR Space R","URSA MINOR Airline / 32 L","URSA MINOR Airline / 32 R"),
                ..Family("Throttle",Levers),
                ..Family("Throttle","URSA MINOR Combat T","URSA MINOR Combat T EX","URSA MINOR 32 throttle",
                    "32 AGP","32 PAC"),
                ..Family("Pedals","Orion Combat / Metal Flight","Orion Combat + damper","Orion 32","Orion 32 + damper",
                    "Cyber Taurus Combat E.B.192 FFB","Cyber Taurus Combat E.B.530 FFB",
                    "Cyber Taurus 32 E.B.192 FFB","Cyber Taurus 32 E.B.530 FFB","Other rudder pedals"),
                ..Family("Steering wheel","32 NWS handwheel L","32 NWS handwheel R"),
                ..Family("Panel","PTO Take Off","PTO 2 Take Off","PCR Combat Ready","MIP MFD 1",
                    "MIP NavyAce UFC 1","MIP CarrierAce UFC 2.0","MIP NavyAce HUD 1","ICP",
                    "32 FCU","32 EFIS L","32 EFIS R","32 MCDU","32 RMP","32 TCAS","32 ECAM",
                    "32 AGP panel","32 PAC panel","PAP 3","PFP 3N","PFP 4","PFP 7","F.PFP.1",
                    "PDC 3N","PDC 3M","Other panel / WINCTRL"),
                ..Family("Game controller","SimAppPro logical controller")
            ];
        }
    }

    internal sealed record Setup(string Grip,string Options,InputId[] Inputs,string Device,
        Dictionary<string,string>? Labels=null);
    internal static Setup Read(Profile profile,string slot)
    {
        try
        {
            if(profile.Data["Hardware"]?[slot]?["Winwing"]?.Deserialize<Setup>() is
                { Grip.Length:<=80,Options.Length:<=96,Inputs.Length:<=140,Device.Length:<=256 } saved &&
                saved.Inputs.All(i=>i!=null && i.Angle==0 && (i.Kind switch
                {
                    "Axis"=>i.Value is "X" or "Y" or "Z" or "RX" or "RY" or "RZ" or "Slider1" or "Slider2",
                    "Hat"=>int.TryParse(i.Value,out var h) && h is >=1 and <=4,
                    "Button"=>int.TryParse(i.Value,out var b) && b is >=1 and <=128,
                    _=>false
                }))) return saved;
        }
        catch(JsonException){}
        return new("","",[],"");
    }
    internal static void Store(Profile profile,string slot,Setup setup)=>
        profile.Data["Hardware"]![slot]!["Winwing"]=JsonSerializer.SerializeToNode(setup);

    internal static View Controls(Profile profile,Slot slot,Model model)
    {
        var config=Read(profile,slot.Id);
        bool matches=config.Device.Length>0 && string.Equals(config.Device,profile.DeviceSelector(slot.Id),StringComparison.OrdinalIgnoreCase);
        var points=(matches?config.Inputs:[]).Select(i=>i with {Device=slot.Id}).Distinct()
            .OrderBy(i=>i.Kind=="Axis"?0:i.Kind=="Hat"?1:2)
            .Select(i=>new Point($"winwing/{i.Kind}/{i.Value}",i.Kind=="Hat"?"POV "+i.Value:i.Display,0,0,
                i.Kind=="Hat"?"HatControl":i.Kind,i,i.Kind=="Hat"?HatLayout.EightWay:HatLayout.Unspecified)).ToArray();
        if(config.Labels!=null)
            for(int i=0;i<points.Length;i++)
                if(config.Labels.TryGetValue(points[i].Key,out var name) && name is {Length:>0 and <=50})
                    points[i]=points[i] with {Label=name};
        return new("winwing","WINWING inputs",Brand+"/"+model.Name,points,slot.Id,slot.Id,false);
    }
}

public partial class MainWindow
{
    private static void CheckWinwing()
    {
        var profile=Profile.Blank();
        var slot=Catalog.Slots[0];
        var sample=Catalog.Models.Single(m=>m.Name=="Cyber Taurus E.B.82 FFB");
        var guid=Guid.NewGuid().ToString("D");
        var controls=new[]{"X","Y","Z","RX","RY","RZ","Slider1","Slider2"}.Select(a=>new InputId("","Axis",a))
            .Concat(Enumerable.Range(1,128).Select(n=>new InputId("","Button",n.ToString())))
            .Concat(Enumerable.Range(1,4).Select(n=>new InputId("","Hat",n.ToString()))).ToArray();
        profile.SetHardware(slot,sample.Type,sample.Brand,sample.Name,guid);
        Winwing.Store(profile,slot.Id,new("ViperAce EX","Shaker",controls,guid));
        var copy=Profile.ForImport(profile);
        var catalog=Winwing.Controls(copy,slot,sample);
        if(catalog.Points.Length!=140 || catalog.Points.Select(p=>p.Key).Distinct().Count()!=140 ||
            catalog.Points.Any(p=>copy.Input(catalog,p)?.Device!=slot.Id) ||
            catalog.Points.Where(HatSlots.IsHat).Sum(h=>HatSlots.DirectionsFor(h).Count())!=32 ||
            Winwing.Read(copy,slot.Id).Grip!="ViperAce EX" || Winwing.Read(copy,slot.Id).Options!="Shaker")
            throw new InvalidDataException("WINWING control inventory or modular setup failed.");
        copy.SetDevice(slot.Id,Guid.NewGuid().ToString("D"));
        if(Winwing.Controls(copy,slot,sample).Points.Length!=0 || Winwing.Controls(profile,slot,sample).Points.Length!=140)
            throw new InvalidDataException("WINWING control list leaked across devices.");
        foreach(var model in Winwing.Models)
        {
            if(model.Name.Contains("Cyber Taurus") && model.Type=="Stick" && !Winwing.Grips(model.Name).Contains("ViperAce EX (F-16EX)"))
                throw new InvalidDataException("WINWING force feedback base missing grips.");
        }
    }

    private sealed class WingPicker
    {
        private readonly ComboBox grip=new(){Width=280,IsEditable=true,Margin=new Thickness(0,3,8,0),
            ToolTip="Installed grip or adapter. Select only parts compatible with your base. Type a custom name if needed."};
        private readonly TextBox options=new(){Margin=new Thickness(0,3,0,0),MaxLength=96,VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="Optional configuration, such as extension, finger lifts, detents, shaker kit or SimAppPro mode."};
        private readonly ComboBox model;
        private readonly StackPanel detail=new(){Visibility=Visibility.Collapsed};
        private readonly StackPanel extra=new(){Visibility=Visibility.Collapsed};
        private Winwing.Setup setup=new("","",[],"");
        internal readonly StackPanel Model=new();
        internal StackPanel Source(TextBox source)
        {
            var box=new StackPanel{Width=source.Width};
            box.Children.Add(source);box.Children.Add(extra);
            return box;
        }
        internal WingPicker(ComboBox model,ComboBox brand,bool matchOnly)
        {
            this.model=model;
            Model.Children.Add(model);
            Model.Children.Add(detail);
            detail.Children.Add(new TextBlock{Text="Installed grip / adapter",FontSize=12});
            detail.Children.Add(grip);
            extra.Children.Add(new TextBlock{Text="Options / SimAppPro mode",FontSize=12});
            extra.Children.Add(options);
            grip.IsEnabled=options.IsEnabled=!matchOnly;
            model.SelectionChanged+=(_,_)=>{
                var selected=model.SelectedItem as string;
                bool wing=brand.SelectedItem as string==Winwing.Brand && selected is not (null or "None");
                var list=Winwing.Grips(selected);
                grip.ItemsSource=list;
                grip.Text="";
                options.Text="";
                detail.Visibility=wing && list.Length>0?Visibility.Visible:Visibility.Collapsed;
                extra.Visibility=wing?Visibility.Visible:Visibility.Collapsed;
            };
        }
        internal void Load(Profile draft,Slot slot)
        {
            setup=Winwing.Read(draft,slot.Id);
            grip.Text=setup.Grip;
            options.Text=setup.Options;
        }
        internal void Capture(VkbDevices.Device device)
        {
            setup=setup with { Device=device.Info.InstanceGuid.ToString("D"),
                Inputs=DetectCustomInputs(device).Select(r=>r.Input).ToArray() };
        }
        internal void Save(Profile draft,Slot slot,string selector)
        {
            var part=Winwing.Grips(model.SelectedItem as string).Length==0?"":grip.Text.Trim();
            var same=string.Equals(selector,setup.Device,StringComparison.OrdinalIgnoreCase);
            Winwing.Store(draft,slot.Id,new(part[..Math.Min(part.Length,80)],options.Text.Trim(),same?setup.Inputs:[],selector,
                same && part==setup.Grip && options.Text.Trim()==setup.Options?setup.Labels:null));
        }
    }

    private int wingPage;
    private TextBlock? wingLast;
    private HashSet<InputId> wingActive=[];
    private void WingTest(HashSet<InputId> active)
    {
        if(wingLast==null || view==null)return;
        var pressed=active.Except(wingActive).FirstOrDefault();
        wingActive=active;
        if(pressed==null)return;
        int index=Array.FindIndex(view.Points,p=>p.Known?.Kind==pressed.Kind && p.Known.Value==pressed.Value);
        wingLast.Text=pressed.Display+(index<0?"":$"  ·  Page {index/42+1}");
    }
    private void DrawWinwing(View current)
    {
        AddCallout.IsEnabled=false;
        var slot=deviceSlots.Single(s=>s.Id==current.Slot);
        var setup=Winwing.Read(profile,slot.Id);
        var model=ModelFor(slot)!;
        var header=Text(string.Join("  ·  ",new[]{model.Name,setup.Grip,setup.Options}.Where(s=>s.Length>0)),19,"Accent");
        header.Width=914;header.TextTrimming=TextTrimming.CharacterEllipsis;header.ToolTip=header.Text;
        Place(header,16,12);
        Place(Text("Read inputs after switching SimAppPro modes. Use Input Test to identify controls, then right-click an input to name it.",13,"Muted"),16,47);
        var read=new Button{Content="Read inputs",ToolTip="Refresh the controls Windows reports for this device. Existing bindings stay in place."};
        read.Click+=(_,_)=>Try(()=>
        {
            var selector=profile.DeviceSelector(slot.Id);
            if(!Guid.TryParse(selector,out var id)){SetStatus("Use Hardware Setup → Identify for this device first.");return;}
            hardware??=new VkbDevices(_=>{});
            var device=hardware.Poll(new WindowInteropHelper(this).Handle).SingleOrDefault(d=>d.Info.InstanceGuid==id);
            if(device==null){SetStatus("Device unavailable. Check the connection and use Identify.");return;}
            var inputs=DetectCustomInputs(device).Select(r=>r.Input).ToArray();
            if(inputs.Length==0){SetStatus("No DirectInput controls reported. Check the device mode in SimAppPro.");return;}
            Winwing.Store(profile,slot.Id,setup with {Inputs=inputs,Device=selector!});
            RefreshViews();
            Angle.SelectedItem=Angle.Items.OfType<View>().First(v=>v.Name=="WINWING inputs");
            Change("Refreshed Windows inputs. Verify controls with Input Test, then save changes to your profile.");
        });
        Place(read,16,76);
        var points=current.Points;
        int count=points.Length;
        Place(Text($"{points.Count(p=>p.Kind=="Axis")} axes   ·   {points.Count(p=>p.Kind=="Button")} buttons   ·   {points.Count(p=>p.Kind=="HatControl")} POV hats",14),162,83);
        wingLast=Text("",13,"Accent");wingActive.Clear();Place(wingLast,439,83);
        if(count==0)
        {
            Place(Text("Select the device in Hardware Setup and click Identify, then Read inputs.",16,"Accent"),16,150);
            Place(Text("Only Windows game controls appear here. Use keyboard bindings for keys sent by SimAppPro.",14,"Muted"),16,190);
            return;
        }
        const int perPage=42;
        int pages=(count+perPage-1)/perPage;
        wingPage=Math.Clamp(wingPage,0,pages-1);
        void Step(int delta){wingPage+=delta;Select(null,null);Render();}
        var prev=new Button{Content="‹  Previous",IsEnabled=wingPage>0};
        var next=new Button{Content="Next  ›",IsEnabled=wingPage+1<pages};
        prev.Click+=(_,_)=>Step(-1);next.Click+=(_,_)=>Step(1);
        Place(prev,654,76);Place(Text($"{wingPage+1} / {pages}",14),776,83);Place(next,848,76);
        for(int i=0;i<count;i++)
        {
            var point=points[i];
            var input=profile.Input(current,point);
            bool pov=point.Kind=="HatControl";
            var button=new Button{Content=new TextBlock{Text=point.Label+(pov?"  ↗":""),TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=119},Width=143,Height=42,FontSize=13,
                ToolTip=pov?"Open directions and detect a separate center click":input==null?"Detect this control":string.Join(", ",profile.EditorAssignments(input).Select(GameActions.Display))};
            if(input!=null && !pov && profile.EditorAssignments(input).Length!=0)button.Foreground=(Brush)FindResource("Accent");
            if(pov && input!=null)WatchTestInput(button,HatSlots.Directions.Select(d=>input with {Angle=d.Angle}));
            else WatchTestInput(button,[input]);
            button.Click+=(_,_)=>{if(pov)OpenHat(point);else Select(point,input);};
            button.MouseRightButtonUp+=(_,e)=>{
                e.Handled=true;
                if(PromptName(point.Label) is not {} updated)return;
                var labels=setup.Labels??[];
                if(string.IsNullOrWhiteSpace(updated))labels.Remove(point.Key);else labels[point.Key]=updated.Trim();
                Winwing.Store(profile,slot.Id,setup with { Labels=labels });
                int page=wingPage;
                RefreshViews();
                Angle.SelectedItem=Angle.Items.OfType<View>().First(v=>v.Name=="WINWING inputs");
                wingPage=page;Render();
                Change("Input label updated. Save changes to keep it in this profile.");
            };
            int n=i-wingPage*perPage;
            if(n>=0 && n<perPage)Place(button,16+n%6*154,126+n/6*49);
        }
        Place(Text("Select an input to assign it. Open a POV to set directions and its center press. Use Windows inputs for axis directions.",13,"Muted"),16,484);
        Place(Text("For split devices, identify each Windows controller in its own slot. Feedback is a manual test only.",13,"Muted"),16,512);
    }
}
