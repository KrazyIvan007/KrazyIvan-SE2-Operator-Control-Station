namespace VkbHosasControl;

internal static class VirpilCm2Views
{
    internal const string Key = "VirpilCM2";

    // Positions follow the official product views. Numbers are manufacturer references, not Windows IDs.
    private static Point Front(string label,int x,int y,HatLayout hat=HatLayout.Unspecified) =>
        VirpilThrottleViews.Callout(label,x,y,571,575,hat:hat);
    private static Point Rear(string label,int x,int y,string kind="Button",HatLayout hat=HatLayout.Unspecified) =>
        VirpilThrottleViews.Callout(label,x,y,580,510,kind,hat);
    private static Point Base(string label,int x,int y,string kind="Button") =>
        VirpilThrottleViews.Callout(label,x,y,472,665,kind);

    internal static readonly View[] All =
    [
        new(Key,"Grip · thumb side","VirpilCM2Front",[
            Front("Thumb button (32)",389,139),
            Front("Upper thumb hat (22–26)",434,120,HatLayout.FourWayClick),
            Front("Outer thumb hat (16–20)",494,133,HatLayout.FourWayClick),
            Front("Lower thumb hat (27–31)",429,170,HatLayout.FourWayClick),
            Front("Thumb button (21)",475,168),
            Front("Lower grip button (33)",390,194),
            Front("Grip wheel · clockwise (15)",483,100),
            Front("Grip wheel · counterclockwise (14)",504,105)
        ]),
        new(Key,"Grip · finger side","VirpilCM2Rear",[
            Rear("Ministick (rX, rY and 13)",289,164,hat:HatLayout.AnalogClick),
            Rear("Finger hat (8–12)",323,161,hat:HatLayout.FourWayClick),
            Rear("Grip rotary · clockwise (6)",486,125),
            Rear("Grip rotary · press (5)",492,135),
            Rear("Grip rotary · counterclockwise (7)",494,143),
            Rear("Outer rotary · clockwise (3)",514,49),
            Rear("Outer rotary · press (1)",517,57),
            Rear("Outer rotary · counterclockwise (2)",519,65),
            Rear("Outer grip button (4)",531,121),
            Rear("Grip analog lever (rZ)",438,168,"Axis")
        ]),
        new(Key,"Base · axes and selector","VirpilCM2Base",[
            Base("Left throttle (Y)",136,298,"Axis"), Base("Right throttle (X)",227,298,"Axis"),
            Base("Auxiliary lever (Z)",380,257,"Axis"),
            .. Enumerable.Range(1,5).Select(position=>Base($"Mode {position} ({59+position})",304+position*15,410))
        ]),
        new(Key,"Base · buttons and guarded switches","VirpilCM2Base",[
            Base("B1 (42)",158,406), Base("B2 (43)",212,406), Base("B3 (44)",269,406),
            Base("B4 (45)",158,456), Base("B5 (46)",212,456), Base("B6 (47)",269,456),
            Base("Back left switch · position 1 (38)",96,396), Base("Back left switch · position 2 (39)",99,409),
            Base("Forward left switch · position 1 (40)",94,454), Base("Forward left switch · position 2 (41)",99,466),
            Base("Back right switch · position 1 (34)",295,270), Base("Back right switch · position 2 (35)",301,280),
            Base("Forward right switch · position 1 (36)",295,326), Base("Forward right switch · position 2 (37)",301,338)
        ]),
        new(Key,"Base · toggles and encoders","VirpilCM2Base",[
            Base("T5 · up (48)",98,510), Base("T5 · down (49)",98,526),
            Base("T6 · up (50)",158,510), Base("T6 · down (51)",158,526),
            Base("T7 · up (52)",220,510), Base("T7 · down (53)",220,526),
            Base("E1 · press (54)",297,513), Base("E1 · counterclockwise (55)",287,522), Base("E1 · clockwise (56)",308,522),
            Base("E2 · press (57)",369,513), Base("E2 · counterclockwise (58)",358,522), Base("E2 · clockwise (59)",380,522)
        ])
    ];
}
