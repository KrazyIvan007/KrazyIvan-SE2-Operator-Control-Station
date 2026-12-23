using System.IO;

namespace VkbHosasControl;

public partial class MainWindow
{
    private static void CheckAzeronCatalog()
    {
        var slot = Catalog.Slots.Single(s => s.Id == "panel2");
        var profile = Profile.Blank();
        foreach (var (device, count) in new[]{(AzeronViews.First,29),(AzeronViews.Second,30)})
        {
            var model = Catalog.Models.Single(m => m.ViewKey == device && m.Type == "Keypad" && m.Brand == "Azeron");
            var views = Views.All.Where(v => v.Device == device).Select(v => v with { Slot=slot.Id, Alias=slot.Id }).ToArray();
            var points = views.SelectMany(v => v.Points).ToArray();
            var stick = points.Single(p => p.Hat == HatLayout.MiniStick);
            var pad = points.Single(p => p.Hat == HatLayout.FourWayClick);
            var buttons = points.Where(p => !HatSlots.IsHat(p)).ToList();
            buttons.AddRange(HatSlots.DirectionsFor(pad).Select(d => HatSlots.Part(pad,d.Key,"Direction")));
            foreach(var center in new[]{pad,stick}) buttons.Add(HatSlots.Part(center,"center","CenterPress"));
            if (views.Length != 3 || buttons.Count != count || buttons.Select(p=>p.Key).Distinct().Count() != count ||
                !HatSlots.HasAnalog(stick) || HatSlots.DirectionsFor(stick).Count()!=8 || !HatSlots.HasCenter(stick) ||
                !HatSlots.HasCenter(pad) || HatSlots.DirectionsFor(pad).Count()!=4 ||
                points.Any(p=>p.X is <=0 or >=1 || p.Y is <=0 or >=1 || p.Known!=null))
                throw new InvalidDataException($"Invalid {model.Name} control coverage.");
            profile.SetHardware(slot,model.Type,model.Brand,model.Name,"Test keypad");
            var saved = new List<(Point Point,InputId Input)>();
            for (int i=0; i<buttons.Count; i++)
                saved.Add((buttons[i], new(slot.Id,"Button",(i+1).ToString())));
            foreach(var channel in new[]{"X","Y"})
                saved.Add((HatSlots.Part(stick,"analog-"+channel,"Axis"),new(slot.Id,"Axis",channel)));
            saved.Add((HatSlots.Part(stick,"north","Direction"),new("keyboard","Keyboard","87")));
            foreach (var (point,input) in saved)
            {
                if (profile.Input(views[0],point)!=null || CanDetectKeypadKey(views[0],point) == (input.Kind=="Axis"))
                    throw new InvalidDataException($"Unexpected preset for {point.Key}");
                profile.Learn(views[0],point,input);
            }
            var file = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".se2controls");
            try
            {
                profile.Save(file);
                profile=Profile.Open(file);
                if(profile.HardwareFor(slot)!=(model.Type,model.Name) || saved.Any(s=>profile.Input(views[0],s.Point)!=s.Input))
                    throw new InvalidDataException($"Could not restore {model.Name} controls.");
            }
            finally { if (File.Exists(file)) File.Delete(file); }
        }
    }
}
