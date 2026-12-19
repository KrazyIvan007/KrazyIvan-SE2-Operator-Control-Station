namespace VkbHosasControl;

internal static class StecsViews
{
    public static readonly string[] Families = ["Modern","Space Left","Space Right"];
    public static readonly string[] Editions = ["Mini","Mini Plus","Standard","Max"];
    public static string Key(string family,string edition) => $"STECS {family} {edition}";
    public static readonly View[] All = (from family in Families
                                         from edition in Editions
                                         from view in Create(family,edition)
                                         select view).ToArray();

    private static IEnumerable<View> Create(string family,string edition)
    {
        var key = Key(family,edition);
        var modern = family == "Modern";
        var left = family == "Space Left";
        var photo = modern ? "StecsModern" : left ? "StecsSpaceL" : "StecsSpaceR";
        // Coordinates refer to the product photograph in VKB's 85 dpi layout templates.
        Point P(string label,double x,double y,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
            modern ? At(label,x,y,322,226,296,387,kind,hat) :
            left ? At(label,x,y,319,190,290,371,kind,hat) : At(label,x,y,317,179,294,381,kind,hat);
        Point Space(string label,int lx,int ly,int rx,int ry,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
            P(label,left ? lx : rx,left ? ly : ry,kind,hat);

        if (modern)
        {
            var premium = edition is "Standard" or "Max";
            yield return new(key,"Grip controls",photo,[
                P("OTS",441,333,hat:HatLayout.MiniStick),
                P("RADIO",415,337,hat:HatLayout.FourWayClick),
                P("BRK",425,358,hat:HatLayout.FourWayClick),
                P("OP EXEC",427,389,hat:HatLayout.FourWayClick),
                P("MB1",498,365,hat:premium ? HatLayout.MiniStick : HatLayout.FourWayClick),
                P("MB2",518,352,hat:HatLayout.FourWayClick),
                P("RST",506,325), P("ENT",535,308), P("Weapon select",559,325),
                P("Thumb wheel axis",401,377,"Axis")
            ]);
            yield return new(key,"Triggers and encoders",photo,[
                P("Aft trigger · left",413,301), P("Aft trigger · right",429,294),
                P("Forward trigger · left",544,378), P("Forward trigger · right",552,369),
                P("Side encoder · up",552,277), P("Side encoder · down",552,288),
                P("Ring finger encoder · up",528,333), P("Ring finger encoder · down",528,344)
            ]);
        }
        else
        {
            yield return new(key,"Grip controls",photo,[
                Space("Main trigger",532,220,409,216),
                Space("Pointer hat",568,214,348,211,hat:HatLayout.FourWayClick),
                Space("HAT1",538,241,385,232,hat:HatLayout.FourWayClick),
                Space("H1",510,246,415,236,hat:HatLayout.TwoWayClick),
                Space("H2",498,331,429,321,hat:HatLayout.TwoWayHorizontalClick),
                Space("Speed limiter",519,301,414,294,hat:HatLayout.TwoWayClick),
                Space("B1",521,274,400,264), Space("B2",487,297,442,284),
                Space("STG X",447,342,465,334,"Axis"), Space("STG Y",458,352,477,342,"Axis"),
                Space("Brake axis",558,284,363,276,"Axis"), Space("Laser axis",543,313,374,298,"Axis")
            ]);
        }

        var baseControls = Enumerable.Range(1,5).Select(mode => modern
            ? P($"Mode {mode}",419+mode,462)
            : Space($"Mode {mode}",520+mode,418,405+mode,415)).ToList();
        if (modern)
            baseControls.AddRange([P("START",448,480),P("SYS",391,456),
                P("MTG left throttle axis",464,433,"Axis"),P("MTG right throttle axis",492,425,"Axis")]);
        else
            baseControls.AddRange([Space("START",546,402,386,400),Space("SYS",504,446,434,442),
                Space("Throttle axis",432,396,500,385,"Axis")]);
        yield return new(key,"Throttle base",photo,baseControls.ToArray());
        if (edition is "Standard" or "Max") yield return new(key,"STEM extension","StecsStem",Stem());
        if (edition is "Mini Plus" or "Max") yield return new(key,"ATEM extension","StecsAtem",Atem());
    }

    private static Point At(string label,double x,double y,double left,double top,double width,double height,
        string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
        new(label,label,(x-left)/width,(y-top)/height,kind,Hat:hat);

    private static Point[] Stem()
    {
        Point P(string label,double x,double y,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
            At(label,x,y,263,148,410,410,kind,hat);
        return [
            P("SW1",484,340,hat:HatLayout.TwoWayClick), P("SW2",529,340,hat:HatLayout.TwoWayClick),
            P("A1",482,414), P("A2",528,414), P("C1",497,450),
            .. Enumerable.Range(1,5).Select(i => P($"B{i}",575,303+(i-1)*36.5)),
            P("Toggle switch · up",358,305), P("Toggle switch · down",358,315),
            P("Landing gear · up",351,391), P("Landing gear · center",347,399), P("Landing gear · down",351,409),
            P("Landing gear lever axis",351,399,"Axis"),
            .. from encoder in new[]{1,2}
               from input in new[]{"counterclockwise","press","clockwise"}
               select P($"EN{encoder} · {input}",420,encoder == 1 ? 340 : 429)
        ];
    }

    private static Point[] Atem()
    {
        Point P(string label,double x,double y,HatLayout hat=HatLayout.Unspecified) =>
            At(label,x,y,227,117,481,481,hat:hat);
        return [
            P("Armed",352,350), P("Safe",579,349),
            P("Button 1",410,343), P("Button 2",448,343),
            P("Button 3",407,375), P("Button 4",447,375),
            P("Multistick",505,344,HatLayout.FourWayClick),
            P("Multistick encoder · clockwise",510,343), P("Multistick encoder · counterclockwise",500,343)
        ];
    }
}
