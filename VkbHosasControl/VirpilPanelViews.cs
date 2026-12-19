namespace VkbHosasControl;

internal static class VirpilPanelViews
{
    private readonly record struct Anchor(int X,int Y);

    // Anchors are measured on the 650 × 516 manufacturer photographs and checked against the VIRPIL button maps.
    private static Point P(string key,Anchor at,string? label=null,string kind="Button") =>
        new(key,label ?? key,at.X/650d,at.Y/516d,kind);

    private static View View(int panel,string title,params Point[] controls) =>
        new($"VPC{panel}",title,$"VirpilPanel{panel}",controls,ShowCustom:title=="RGB buttons" || title=="Push buttons");

    private static IEnumerable<Point> Buttons(string key,Anchor[] anchors,string label="B",int start=1) =>
        anchors.Select((anchor,i)=>P($"{key} {i+start}",anchor,$"{label}{i+start}"));

    private static IEnumerable<Point> Toggles(string key,Anchor[] anchors,string label,int start=1) =>
        from pair in anchors.Select((anchor,i)=>(anchor,number:i+start))
        from end in new[]{(Key:"up",Offset:-5),(Key:"down",Offset:5)}
        select P($"{key} {pair.number} · {end.Key}",pair.anchor with { Y=pair.anchor.Y+end.Offset },
            $"{label}{pair.number} · {end.Key}");

    private static IEnumerable<Point> Centers(string key,Anchor[] anchors,string label,int start=1) =>
        anchors.Select((anchor,i)=>P($"{key} center {i+start}",anchor,$"{label}{i+start} · center"));

    private static IEnumerable<Point> Encoders(Anchor[] anchors) =>
        from pair in anchors.Select((anchor,i)=>(anchor,number:i+1))
        from action in new[]{(Key:"counterclockwise",Offset:-7),(Key:"press",Offset:0),(Key:"clockwise",Offset:7)}
        select P($"Encoder {pair.number} · {action.Key}",pair.anchor with { X=pair.anchor.X+action.Offset },
            $"E{pair.number} · {action.Key}");

    public static readonly View[] All = [
        ..PanelOne(),..PanelTwo(),..PanelThree(),
        ..Enumerable.Range(1,3).Select(panel=>new View($"VPC{panel}","Previously added callouts",
            "schematic:panel",[],RequiresCustom:true))
    ];

    private static IEnumerable<View> PanelOne()
    {
        Anchor[] momentary=[new(303,174),new(347,196),new(391,221),new(257,198),new(300,222),new(344,250)];
        yield return View(1,"RGB buttons",[..Buttons("RGB button",[
            new(213,141),new(251,161),new(173,159),new(211,182),new(132,181),new(169,205),
            new(442,114),new(480,133),new(519,154),new(405,134),new(444,153),new(484,174)])]);
        yield return View(1,"Switches",[
            ..Toggles("Momentary toggle",momentary,"T",5).Select((p,i)=>p with
                {Key=$"Momentary toggle {i/2+1} · {(i%2==0 ? "up" : "down")}" }),
            ..Toggles("Latched toggle",[new(259,110),new(304,135)],"T",3).Select((p,i)=>p with
                {Key=$"Latched toggle {i/2+1} · {(i%2==0 ? "up" : "down")}" }),
            ..Toggles("Guarded toggle",[new(316,70),new(361,94)],"T")
        ]);
        yield return View(1,"Toggle centers · firmware mapped",
            [..momentary.Select((p,i)=>P($"Momentary toggle center {i+1}",p,$"T{i+5} · center"))]);
        yield return View(1,"Encoders and axes",[
            ..Encoders([new(198,232),new(245,259),new(292,287)]),
            P("Slider dial axis",new(363,153),"SLDR · axis","Axis"),
            P("Rotary dial axis",new(433,185),"DIAL · axis","Axis")
        ]);
    }

    private static IEnumerable<View> PanelTwo()
    {
        yield return View(2,"RGB buttons",[..Buttons("RGB button",[
            new(391,203),new(394,173),new(363,189),new(361,217),new(342,278),
            new(379,299),new(309,296),new(344,318),new(272,317),new(308,339)])]);
        yield return View(2,"T1–T6 toggle switches",[..Toggles("Toggle",[
            new(199,216),new(236,240),new(269,258),new(156,239),new(190,258),new(226,279)],"T")]);
        yield return View(2,"T7–T10 guarded and rocker switches",[..Toggles("Toggle",[
            new(429,199),new(479,225),new(378,246),new(419,271)],"T",7)]);
        yield return View(2,"Encoders",[..Encoders([new(238,202),new(273,220),new(312,243)])]);
        yield return View(2,"Landing gear lever",
            P("Gear up",new(375,11),"Gear · up"),
            P("Gear center",new(366,25),"Gear · center"),
            P("Gear down",new(356,44),"Gear · down"),
            P("Landing gear lever axis",new(339,74),"Gear · axis if configured","Axis"));
    }

    private static IEnumerable<View> PanelThree()
    {
        Anchor[] toggles=[new(281,285),new(309,265),new(341,247),new(431,276),new(461,259),new(497,231),new(524,213)];
        Anchor[] threePosition=[new(398,139),new(327,203),new(374,159)];
        yield return View(3,"Axis levers",
            P("Lever 1",new(80,128),"Lever 1 · X","Axis"), P("Lever 2",new(145,98),"Lever 2 · Y","Axis"),
            P("Lever 3",new(202,64),"Lever 3 · RX","Axis"), P("Lever 4",new(251,44),"Lever 4 · RY","Axis"));
        yield return View(3,"Push buttons",[
            ..Buttons("RGB tactile switch",[
                new(240,221),new(271,244),new(206,242),new(242,267),
                new(359,232),new(391,211),new(418,191),new(446,173),new(426,232),new(455,211)],"B").Select((p,i)=>i < 4 ? p : p with { Label=$"B{i+4}" }),
            ..CircularButtons()
        ]);
        yield return View(3,"Toggle switches",[
            ..Toggles("Toggle",toggles,"T",2).Select((p,i)=>p with
                {Key=$"Toggle {i/2+1} · {(i%2==0 ? "up" : "down")}" }),
            ..Toggles("Latching toggle",threePosition,"Three-position switch "),
            ..Centers("Latching toggle",threePosition,"Three-position switch ")
        ]);
        yield return View(3,"Toggle centers · firmware mapped",
            [..toggles.Select((p,i)=>P($"Toggle center {i+1}",p,$"T{i+2} · center"))]);
        yield return View(3,"Encoders and mode dial",[
            ..Encoders([new(394,250),new(480,192)]),
            ..new Anchor[]{new(336,295),new(329,314),new(337,329),new(353,340),new(372,341)}
                .Select((at,i)=>P($"Mode {i+1}",at,$"Mode · {i+1}"))
        ]);
    }

    private static IEnumerable<Point> CircularButtons() =>
        new Anchor[]{new(267,203),new(296,187),new(324,171)}
            .Select((at,i)=>P($"Momentary button {i+1}",at,$"B{i+5} · push"));
}
