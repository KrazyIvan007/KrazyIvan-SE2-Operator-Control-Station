namespace VkbHosasControl;

internal static class VirpilThrottleViews
{
    internal const string Cm3 = "VirpilCM3";
    internal const string Cm4 = "VirpilCM4";
    internal const string Cdt = "VirpilCdt";

    internal static Point Callout(string label,int x,int y,int width,int height,string kind="Button",
        HatLayout hat=HatLayout.Unspecified) => new(label,label,x/(double)width,y/(double)height,kind,Hat:hat);

    private static Point Cm3Front(string label,int x,int y,HatLayout hat=HatLayout.Unspecified) =>
        Callout(label,x-78,y-334,526,520,hat:hat);
    private static Point Cm3Rear(string label,int x,int y,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
        Callout(label,x-943,y-219,507,471,kind,hat);
    private static Point CdtFront(string label,int x,int y,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
        Callout(label,x-250,y-207,461,478,kind,hat);
    private static Point CdtRear(string label,int x,int y,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
        Callout(label,x-1015,y-423,465,468,kind,hat);
    private static Point Cm4Front(string label,int x,int y,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
        Callout(label,x-145,y-141,887,933,kind,hat);
    private static Point Cm4Rear(string label,int x,int y,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
        Callout(label,x-116,y-221,974,864,kind,hat);

    // CM3 and CDT positions and reference numbers follow the standard VIRPIL control maps.
    // CM4 names follow its photographed locations where the manual does not give a unique name.
    internal static readonly View[] All =
    [
        new(Cm3,"Grip · thumb side","VirpilCM3Front",[
            Cm3Front("Thumb button (32)",408,490), Cm3Front("Upper thumb hat (22–26)",449,466,HatLayout.FourWayClick),
            Cm3Front("Outer thumb hat (16–20)",506,457,HatLayout.FourWayClick),
            Cm3Front("Lower thumb hat (27–31)",447,516,HatLayout.FourWayClick),
            Cm3Front("Thumb button (21)",505,501), Cm3Front("Lower grip button (33)",425,540),
            Cm3Front("Grip wheel · clockwise (15)",487,427), Cm3Front("Grip wheel · counterclockwise (14)",496,428)
        ]),
        new(Cm3,"Grip · finger side","VirpilCM3Rear",[
            Cm3Rear("Ministick (rX, rY and 13)",1050,317,hat:HatLayout.AnalogClick),
            Cm3Rear("Finger hat (8–12)",1096,327,hat:HatLayout.FourWayClick),
            Cm3Rear("Analog lever (rZ)",1133,344,"Axis"),
            Cm3Rear("Inner rotary · clockwise (6)",1187,345), Cm3Rear("Inner rotary · press (5)",1184,358),
            Cm3Rear("Inner rotary · counterclockwise (7)",1178,370), Cm3Rear("Outer button (4)",1218,374),
            Cm3Rear("Outer rotary · clockwise (3)",1304,337), Cm3Rear("Outer rotary · press (1)",1305,351),
            Cm3Rear("Outer rotary · counterclockwise (2)",1306,367)
        ]),
        new(Cm3,"Base · axes","VirpilCM3Rear",[
            Cm3Rear("Left throttle (Y)",1125,499,"Axis"), Cm3Rear("Right throttle (X)",1200,520,"Axis"),
            Cm3Rear("Auxiliary lever (Z)",1043,434,"Axis")
        ]),
        new(Cm3,"Base · buttons and modes","VirpilCM3Front",[
            Cm3Front("B1 (42)",254,648), Cm3Front("B2 (43)",296,665), Cm3Front("B3 (44)",337,683),
            Cm3Front("B4 (45)",219,669), Cm3Front("B5 (46)",258,687), Cm3Front("B6 (47)",300,707),
            .. Enumerable.Range(1,5).Select(i=>Cm3Front($"Mode {i} ({59+i})",345+i*8,717+i*4))
        ]),
        new(Cm3,"Base · switches and encoders","VirpilCM3Front",[
            Cm3Front("Left rear switch · position 1 (38)",209,616), Cm3Front("Left rear switch · position 2 (39)",216,630),
            Cm3Front("Left front switch · position 1 (40)",172,638), Cm3Front("Left front switch · position 2 (41)",178,651),
            Cm3Front("Right rear switch · position 1 (34)",451,618), Cm3Front("Right rear switch · position 2 (35)",459,631),
            Cm3Front("Right front switch · position 1 (36)",408,648), Cm3Front("Right front switch · position 2 (37)",418,662),
            Cm3Front("Left toggle · up (48)",139,653), Cm3Front("Left toggle · down (49)",140,675),
            Cm3Front("Middle toggle · up (50)",184,676), Cm3Front("Middle toggle · down (51)",184,696),
            Cm3Front("Right toggle · up (52)",221,695), Cm3Front("Right toggle · down (53)",224,716),
            Cm3Front("E1 · press (54)",278,729), Cm3Front("E1 · counterclockwise (55)",269,741), Cm3Front("E1 · clockwise (56)",286,741),
            Cm3Front("E2 · press (57)",326,749), Cm3Front("E2 · counterclockwise (58)",317,763), Cm3Front("E2 · clockwise (59)",335,763)
        ]),
        new(Cdt,"Grip · thumb side","VirpilCdtFront",[
            CdtFront("Upper thumb hat (10–14)",597,299,hat:HatLayout.FourWayClick),
            CdtFront("Ministick (rX, rY and 15)",648,320,hat:HatLayout.AnalogClick),
            CdtFront("Thumb button (16)",563,341), CdtFront("Lower grip button (17)",521,379),
            CdtFront("Lower thumb hat (18–22)",604,368,hat:HatLayout.FourWayClick)
        ]),
        new(Cdt,"Grip · finger side","VirpilCdtRear",[
            CdtRear("Upper dial axis",1079,455,"Axis"), CdtRear("Upper dial press (9)",1087,446),
            CdtRear("Finger hat (4–8)",1123,543,hat:HatLayout.FourWayClick),
            CdtRear("Left grip button (2)",1192,584), CdtRear("Right grip button (3)",1328,532),
            CdtRear("Outer slider axis",1437,540,"Axis"), CdtRear("Outer slider press (1)",1449,541)
        ]),
        new(Cdt,"Base · throttle axes","VirpilCdtFront",[
            CdtFront("Left throttle (X)",378,407,"Axis"), CdtFront("Right throttle (Y)",462,453,"Axis"),
            CdtFront("Auxiliary lever (Z)",641,456,"Axis")
        ]),
        new(Cm4,"Grip · thumb side","VirpilCM4Front",[
            Cm4Front("Upper thumb hat",832,294,hat:HatLayout.FourWayClick),
            Cm4Front("Ministick",900,318,hat:HatLayout.AnalogClick),
            Cm4Front("Thumb button",795,354), Cm4Front("Lower grip button",728,407),
            Cm4Front("Lower thumb hat",846,383,hat:HatLayout.FourWayClick)
        ]),
        new(Cm4,"Grip · finger side","VirpilCM4Rear",[
            Cm4Rear("Upper dial axis",252,280,"Axis"), Cm4Rear("Upper dial press",249,261),
            Cm4Rear("Finger hat",299,424,hat:HatLayout.FourWayClick),
            Cm4Rear("Left grip button",398,485), Cm4Rear("Right grip button",573,442),
            Cm4Rear("Outer slider axis",739,443,"Axis"), Cm4Rear("Outer slider press",765,481)
        ]),
        new(Cm4,"Base · axes and buttons","VirpilCM4Front",[
            Cm4Front("Left throttle",500,528,"Axis"), Cm4Front("Right throttle",653,564,"Axis"),
            Cm4Front("Auxiliary lever",897,507,"Axis"),
            Cm4Front("B3",367,640), Cm4Front("B2",433,654), Cm4Front("B1",491,674),
            Cm4Front("B6",320,678), Cm4Front("B5",389,704), Cm4Front("B4",455,721),
            Cm4Front("Red base button",591,697)
        ]),
        new(Cm4,"Base · toggles and encoders","VirpilCM4Front",[
            Cm4Front("T1 · up",662,681), Cm4Front("T1 · down",661,723), Cm4Front("T1 · center if reported",659,703),
            Cm4Front("T2 · up",734,702), Cm4Front("T2 · down",731,749), Cm4Front("T2 · center if reported",733,726),
            Cm4Front("E1 · press",549,742), Cm4Front("E1 · counterclockwise",537,755), Cm4Front("E1 · clockwise",560,755),
            Cm4Front("E2 · press",649,774), Cm4Front("E2 · counterclockwise",637,787), Cm4Front("E2 · clockwise",661,787)
        ])
    ];
}
