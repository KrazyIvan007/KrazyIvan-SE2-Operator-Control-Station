using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace VkbHosasControl;

internal static class HardwareSchematics
{
    // Schematic controls use the same detection and binding path as photographic callouts.
    public static readonly View[] All =
    [
        .. Pad("XboxPC","Xbox / PC",true), .. Pad("DirectInput","DirectInput",false),
        .. Pad("Xbox","Xbox Wireless",true,share:true), .. Pad("Elite","Xbox Elite Series 2",true,elite:true),
        .. Pad("F310","F310",false), .. Pad("F510","F510",false), .. Pad("F710","F710",false),
        .. Pad("DS4","DualShock 4",false,sony:true), .. Pad("DualSense","DualSense",false,sony:true,dualsense:true),
        .. X52("X52"), .. X52("X52Pro"),
        .. Rhino("X55",false), .. Rhino("X56",true),
        Panel("FlightSwitch","Flight Switch Panel","Battery|Alternator|Avionics master|Fuel pump|De-ice|Pitot heat|Cowl flaps|Panel lights|Beacon|Navigation lights|Strobe|Taxi lights|Landing lights|Magnetos off|Magnetos right|Magnetos left|Magnetos both|Engine start|Gear up|Gear down"),
        Panel("FlightMulti","Flight Multi Panel","Autopilot|Heading|Navigation|IAS|Altitude|Vertical speed|Approach|Back course|Autothrottle|Flaps up|Flaps down|Trim up|Trim down|Adjustment clockwise|Adjustment counterclockwise|Selector ALT|Selector VS|Selector IAS|Selector HDG|Selector CRS"),
        Face("MozaES","ES rim and R5 base","wheel",[
            .. Row("A|B|X|Y",.62,.17,.065), .. Row("BOX|WIP|FL|PL",.15,.17,.065),
            .. Row("CAM|R|N|P",.15,.70,.065), .. Row("HOME|MENU|RADIO|START",.62,.70,.065),
            H("Directional pad",.28,.43), B("Left shift paddle",.14,.48),B("Right shift paddle",.86,.48),
            A("Steering",.50,.48)]),
        Face("MozaLite","Pedal deck","pedals",[A("Brake",.29,.44),A("Accelerator",.53,.44),A("Optional clutch",.76,.44)]),
        Face("TWCS","Throttle grip","throttle",[
            H("POV",.66,.24),H("Upper four-way switch",.77,.34,HatLayout.FourWay),
            H("Lower four-way switch",.77,.51,HatLayout.FourWay),H("Ministick",.45,.27,HatLayout.AnalogClick),
            .. Row("BTN 1|BTN 2|BTN 3|BTN 4|BTN 5",.27,.38,.09)]),
        Face("TWCS","Base and axes","throttle",[A("Throttle",.5,.70),A("Rocker",.39,.30),A("Antenna dial",.74,.38),A("Optional rudder input",.50,.82)]),
        Face("Sol6","Throttle grip","throttle",[
            H("Eight-way POV",.75,.22), H("Directional switch 7–10",.65,.32,HatLayout.FourWay),
            H("Directional switch 11–14",.75,.49,HatLayout.FourWay),H("Ministick · BTN 6",.44,.29,HatLayout.AnalogClick),
            .. Row("BTN 1|BTN 2|BTN 3|BTN 4|BTN 5",.27,.41,.09)]),
        Face("Sol6","Base and axes","throttle",[A("Throttle",.50,.68),A("Rocker",.39,.31),A("Antenna dial",.75,.40)]),
        .. Virpil()
    ];

    private static View Face(string key,string name,string shape,Point[] points) =>
        new(key,name,"schematic:"+shape,points);
    private static Point B(string name,double x,double y) => new(name,name,x,y);
    private static Point A(string name,double x,double y) => new(name,name,x,y,"Axis");
    private static Point H(string name,double x,double y,HatLayout hat=HatLayout.EightWay) => new(name,name,x,y,"HatControl",Hat:hat);
    private static IEnumerable<Point> Row(string names,double x,double y,double spacing) =>
        names.Split('|').Select((name,i)=>B(name,x+i*spacing,y));
    private static View Panel(string key,string name,string names)
    {
        var controls=names.Split('|');
        return Face(key,name,"panel",controls.Select((name,i) =>
            B(name,.16+(i%5)*.17,.22+(i/5)*(.60/Math.Max(1,(controls.Length-1)/5)))).ToArray());
    }
    private static IEnumerable<View> Pad(string key,string name,bool offset,bool share=false,bool elite=false,bool sony=false,bool dualsense=false)
    {
        var leftY=offset ? .37 : .63;
        var rightY=.63;
        var padY=offset ? .65 : .37;
        yield return Face(key,name+" · face","pad",[
            H("Left stick",offset ? .23 : .37,leftY,HatLayout.AnalogClick),
            H("Right stick",.62,rightY,HatLayout.AnalogClick),H("D-pad",offset ? .38 : .23,padY),
            B(sony?"Triangle":"Y / upper face button",.77,.26),B(sony?"Square":"X / left face button",.69,.38),
            B(sony?"Circle":"B / right face button",.85,.38),B(sony?"Cross":"A / lower face button",.77,.50),
            B(sony?(dualsense?"Create":"Share"):offset?"View":"Back / select",.41,.34),
            B(sony?"Options":offset?"Menu":"Start",.59,.34),
            B(sony?"PS":offset?"Xbox / Guide":"Home / Guide",.50,.49),
            .. sony ? new[]{B("Touchpad press",.50,.20)} : [],
            .. share ? new[]{B("Share",.50,.38)} : [],
            .. dualsense ? new[]{B("Mute",.50,.58)} : []
        ]);
        yield return Face(key,"Shoulders and rear","pad",[
            B(sony?"L1":"Left bumper",.22,.25), B(sony?"R1":"Right bumper",.78,.25),
            A(sony?"L2":"Left trigger",.22,.42), A(sony?"R2":"Right trigger",.78,.42),
            .. elite ? Row("Left upper paddle|Left lower paddle|Right lower paddle|Right upper paddle",.23,.68,.18) : []
        ]);
    }
    private static IEnumerable<View> X52(string key)
    {
        yield return Face(key,"Stick grip","stick",[
            H("POV 1",.40,.27),H("POV 2",.57,.27,HatLayout.FourWay),
            B("Trigger stage 1",.49,.52),B("Trigger stage 2",.54,.52),B("Safe fire",.54,.40),
            B("Fire A",.32,.39),B("Fire B",.65,.35),B("Fire C",.59,.48),B("Pinky switch",.47,.60)]);
        yield return Face(key,"Stick base","stick",[
            A("Stick X",.44,.60),A("Stick Y",.55,.60),A("Twist",.50,.46),
            .. Row("T1|T2|T3|T4|T5|T6",.16,.82,.135),
            .. Row("Mode 1|Mode 2|Mode 3",.35,.23,.12)]);
        yield return Face(key,"Throttle grip","throttle",[
            H("Throttle hat",.66,.31,HatLayout.EightWay),H("Mouse controller",.75,.47,HatLayout.AnalogClick),
            A("Slider",.69,.55),A("Rotary 1",.40,.31),A("Rotary 2",.51,.31),
            .. Row("Fire D|Fire E|Clutch|Wheel press",.22,.52,.13),
            B("Left mouse button",.78,.41),
            B("Wheel up",.62,.38),B("Wheel down",.62,.47)]);
        yield return Face(key,"Throttle base","throttle",[A("Throttle",.49,.70)]);
    }
    private static IEnumerable<View> Rhino(string family,bool analog)
    {
        yield return Face(family+"Stick","Stick grip","stick",[
            H("POV",.38,.26),H("Upper hat",.55,.25,HatLayout.FourWay),H("Side hat",.66,.40,HatLayout.FourWay),
            .. analog ? new[]{H("Thumb ministick",.41,.43,HatLayout.AnalogClick)} : new[]{B("Thumb button",.41,.43)},
            B("Trigger",.52,.52),B("Face button",.33,.35),B("Pinky button",.49,.65),
            .. analog ? new[]{B("Second head button",.61,.33),B("Flying pinkie lever",.56,.60)} : []]);
        yield return Face(family+"Stick","Stick base","stick",[A("X axis",.38,.72),A("Y axis",.62,.72),A("Twist axis",.50,.47)]);
        yield return Face(family+"Throttle","Throttle grips","throttle",[
            H("H3",.39,.28,HatLayout.FourWay),H("H4",.55,.31,HatLayout.FourWay),
            .. analog ? new[]{H("Throttle ministick",.72,.37,HatLayout.AnalogClick)} : [],
            A("Rotary 1",.38,.42),A("Rotary 2",.58,.45),B("Button E",.70,.27),B("Button F",.67,.49),
            B("Wheel up",.28,.40),B("Wheel down",.28,.51),B("Wheel press",.32,.45),
            .. analog ? new[]{B("G rotary press",.61,.47),B("H",.73,.51),B("I",.73,.58),B("Latch",.48,.56)} : []]);
        yield return Face(family+"Throttle","Throttle base","throttle",[
            A("Left throttle",.34,.56),A("Right throttle",.66,.56),A("Rotary 3",.25,.70),A("Rotary 4",.75,.70),
            .. Row("SW1|SW2|SW3|SW4|SW5|SW6",.16,.82,.135),
            .. Row("TGL1|TGL2|TGL3|TGL4",.25,.91,.16),
            .. Row("Mode 1|Mode 2|Mode 3",.36,.23,.14)]);
    }
    private static IEnumerable<View> Virpil()
    {
        yield return Face("VMax","Throttle grips","throttle",[
            H("Upper four-way hat",.43,.22,HatLayout.FourWayClick),
            H("Middle four-way hat",.57,.34,HatLayout.FourWayClick),
            H("Lower two-way hat",.63,.47,HatLayout.TwoWayClick),
            H("Analog stick",.34,.38,HatLayout.AnalogClick),
            A("Contactless dial axis",.64,.26), B("Contactless dial press",.69,.30),
            A("Digital dial axis",.32,.55), B("Digital dial press",.37,.59)]);
        yield return Face("VMax","Throttle base axes","throttle",[
            A("Left throttle",.34,.57),A("Right throttle",.65,.57),A("Auxiliary lever",.76,.64)]);
        yield return Panel("VMax","Momentary buttons",Buttons("Momentary button",12));
        yield return Panel("VMax","Toggles and mode dial",Switches("Momentary toggle",5)+"|"+Buttons("Mode",5));
        yield return Panel("VMax","Toggle centers · firmware mapped",Buttons("Momentary toggle center",5));
        yield return Panel("VMax","Encoders",Encoders(2));
    }

    private static string Buttons(string label,int count) =>
        string.Join("|",Enumerable.Range(1,count).Select(i=>$"{label} {i}"));

    private static string Switches(string label,int count) =>
        string.Join("|",from i in Enumerable.Range(1,count)
                        from direction in new[]{"up","down"}
                        select $"{label} {i} · {direction}");

    private static string Encoders(int count) =>
        string.Join("|",from i in Enumerable.Range(1,count)
                        from input in new[]{"counterclockwise","press","clockwise"}
                        select $"Encoder {i} · {input}");
    public static DrawingImage Draw(View view)
    {
        if (AzeronViews.IsKeypad(view)) return AzeronViews.Towers(view);
        var graphic=new DrawingGroup();
        using (var dc=graphic.Open())
        {
            var outline=new Pen(Brushes.SlateGray,3);
            var shell=new SolidColorBrush(Color.FromRgb(32,48,65));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(14,23,34)),null,new Rect(0,0,480,360));
            switch (view.Photo)
            {
                case "schematic:pad":
                    dc.DrawRoundedRectangle(shell,outline,new Rect(48,56,384,221),87,87);
                    dc.DrawEllipse(shell,outline,new System.Windows.Point(116,246),55,67);
                    dc.DrawEllipse(shell,outline,new System.Windows.Point(365,246),55,67);
                    break;
                case "schematic:wheel":
                    dc.DrawEllipse(shell,outline,new System.Windows.Point(240,181),210,150);
                    dc.DrawEllipse(Brushes.MidnightBlue,outline,new System.Windows.Point(240,181),157,108);
                    dc.DrawRoundedRectangle(shell,outline,new Rect(66,68,347,211),65,65);
                    break;
                case "schematic:stick":
                    dc.DrawRoundedRectangle(shell,outline,new Rect(47,242,386,100),24,24);
                    dc.DrawRoundedRectangle(shell,outline,new Rect(121,65,230,190),53,53);
                    break;
                case "schematic:throttle":
                    dc.DrawRoundedRectangle(shell,outline,new Rect(49,179,382,164),27,27);
                    dc.DrawRoundedRectangle(shell,outline,new Rect(97,62,293,158),44,44);
                    break;
                case "schematic:pedals":
                    dc.DrawRoundedRectangle(shell,outline,new Rect(47,91,386,205),25,25);
                    foreach(var x in new[]{139,254,365})
                        dc.DrawRoundedRectangle(Brushes.MidnightBlue,outline,new Rect(x-29,103,58,118),10,10);
                    break;
                default:
                    dc.DrawRoundedRectangle(shell,outline,new Rect(38,49,404,278),22,22);
                    break;
            }

            var caption=new FormattedText(view.Device+"  /  "+view.Name,CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,new Typeface("Segoe UI"),14,Brushes.LightSteelBlue,1);
            dc.DrawText(caption,new System.Windows.Point(16,12));
            foreach(var point in view.Points)
            {
                var center=new System.Windows.Point(point.X*480,point.Y*360);
                var fill=point.Kind=="Axis" ? Brushes.Teal : HatSlots.IsHat(point) ? Brushes.SteelBlue : Brushes.DarkSlateGray;
                dc.DrawEllipse(fill,outline,center,13,13);
                if (point.Kind=="Axis")
                    dc.DrawLine(new Pen(Brushes.White,2),new System.Windows.Point(center.X-6,center.Y),new System.Windows.Point(center.X+6,center.Y));
                else if (HatSlots.IsHat(point))
                {
                    var mark=new Pen(Brushes.White,2);
                    dc.DrawLine(mark,new System.Windows.Point(center.X-6,center.Y),new System.Windows.Point(center.X+6,center.Y));
                    dc.DrawLine(mark,new System.Windows.Point(center.X,center.Y-6),new System.Windows.Point(center.X,center.Y+6));
                }
            }
        }
        graphic.Freeze();
        return new DrawingImage(graphic);
    }
}

