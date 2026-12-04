namespace VkbHosasControl;

internal static class VkbModuleViews
{
    // Coordinates are measured on the manufacturer templates at 85 DPI, then normalized to the embedded product photo.
    private static View Layout(string model,double left,double top,double size,params (string Label,int X,int Y,string Kind)[] controls) =>
        new(model,"Control layout",model,controls.Select(control =>
            new Point(control.Label,control.Label,(control.X-left)/size,(control.Y-top)/size,control.Kind)).ToArray());

    public static readonly View[] All =
    [
        Layout("THQ",255.57,147.64,410.38,
            ("Left lever",383,249,"Axis"),("Center lever",449,250,"Axis"),("Right lever",508,261,"Axis"),
            ("A1",424,387,"Button"),("A2",455,370,"Button"),("A3",507,348,"Button"),("A4",545,336,"Button"),
            ("B1",452,441,"Button"),("B2",575,390,"Button"),("C1",488,429,"Button"),("C2",535,403,"Button")),
        Layout("THQV",255.57,147.64,410.38,
            ("Left lever",467,407,"Axis"),("Center lever",545,383,"Axis"),("Right lever",601,353,"Axis"),
            ("A1",551,285,"Button"),("A2",510,306,"Button"),("A3",458,326,"Button"),("A4",414,337,"Button"),
            ("B1",515,240,"Button"),("B2",378,288,"Button"),("C1",474,254,"Button"),("C2",420,273,"Button")),
        Layout("FSMGA",274.12,212.92,387.36,
            ("HDG",348,373,"Button"),("TRK",352,399,"Button"),("NAV",358,428,"Button"),("APR",362,456,"Button"),
            ("ALT",590,334,"Button"),("LVL",594,358,"Button"),("VNAV",599,387,"Button"),("IAS",603,411,"Button"),
            ("AP",447,346,"Button"),("FD",497,337,"Button"),("YD",477,375,"Button"),("VS",468,418,"Button"),
            ("Avionics",425,472,"Button"),("Landing Lights",468,465,"Button"),("Strobe",513,456,"Button"),("Nav Lights",554,450,"Button"),
            ("HDG/TRK encoder push",416,375,"Button"),("HDG/TRK clockwise",428,371,"Button"),("HDG/TRK counterclockwise",404,379,"Button"),
            ("ALT SEL encoder push",535,354,"Button"),("ALT SEL clockwise",547,351,"Button"),("ALT SEL counterclockwise",525,358,"Button"),
            ("VS encoder up",502,397,"Button"),("VS encoder down",508,419,"Button")),
        Layout("SEMV",262.65,147.64,410.38,
            ("Start",545,307,"Button"),("C1",456,278,"Button"),("A1",579,343,"Button"),("A2",587,374,"Button"),
            ("B1",460,338,"Button"),("B2",489,330,"Button"),("B3",514,320,"Button"),
            ("Mode 1",546,275,"Button"),("Mode 2",543,264,"Button"),("Mode 3",537,253,"Button"),("Mode 4",530,244,"Button"),
            ("Gear up",375,283,"Button"),("Gear center",388,293,"Button"),("Gear down",402,299,"Button"),("Gear axis",394,278,"Axis"),
            ("Flaps position 1",420,371,"Button"),("Flaps position 2",428,376,"Button"),("Flaps position 3",437,381,"Button"),
            ("Flaps position 4",446,386,"Button"),("Flaps axis",449,363,"Axis"),
            ("SW1 up",485,374,"Button"),("SW1 push",493,392,"Button"),("SW1 down",498,405,"Button"),
            ("SW2 up",517,360,"Button"),("SW2 push",525,379,"Button"),("SW2 down",532,394,"Button")),
        Layout("VKBRudders",0,0,600,("Rudder (linked pedals)",299,288,"Axis")),
    ];
}
