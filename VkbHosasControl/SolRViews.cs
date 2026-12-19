namespace VkbHosasControl;

internal static class SolRViews
{
    // Controls follow the SOL-R manual. The grip and base anchors use the product photography crops.
    private static Point P(string label,double x,double y,string kind="Button",HatLayout layout=HatLayout.Unspecified) =>
        new(label,label,x,y,kind,Hat:layout);

    public static readonly View[] All = new[]{"L","R"}.SelectMany(hand =>
    {
        var left = hand=="L";
        var key = "SolR" + hand;
        Point GripPoint(string label,double x,double y,string kind="Button",HatLayout layout=HatLayout.Unspecified) =>
            P(label,(x-103)/217,(y-85)/172,kind,layout);
        View Grip(bool pov) => new(key,pov ? "Grip · POV enabled" : "Grip · POV disabled","SolRGrip"+hand,[
            GripPoint("Left face hat",172,124,layout:left && pov ? HatLayout.EightWay : HatLayout.FourWayClick),
            GripPoint("Right face hat",250,125,layout:!left && pov ? HatLayout.EightWay : HatLayout.FourWayClick),
            GripPoint("Analog ministick",211,118,layout:HatLayout.AnalogClick),
            GripPoint("Left face button · 35",185,154),GripPoint("Right face button · 39",237,154),
            GripPoint("Scroll wheel up · 37",211,171),GripPoint("Scroll wheel push · 36",211,178),
            GripPoint("Scroll wheel down · 38",211,185),GripPoint("Grip twist",211,237,"Axis")
        ]);
        return new[]{Grip(true),Grip(false),
            new View(key,"Trigger side","SolRTrigger"+hand,[
                P("Main trigger · 24",left ? .66 : .36,.51),P("Inner trigger button · 25",left ? .47 : .54,.55),
                P("Upper trigger · 26",left ? .89 : .075,.35),P("Upper trigger second position · 27",left ? .91 : .095,.40),
                P("Lower removable button · 28",left ? .385 : .635,.91)
            ]),
            new View(key,"Base · Switches and buttons","SolRBase",[
                BasePoint("Toggle 1 up",241,230),BasePoint("Toggle 1 down",241,239),
                BasePoint("Toggle 2 up",288,230),BasePoint("Toggle 2 down",288,239),
                BasePoint("Toggle 3 up",563,230),BasePoint("Toggle 3 down",563,239),
                BasePoint("Toggle 4 up",515,230),BasePoint("Toggle 4 down",515,239),
                BasePoint("Base button 5",240,275),BasePoint("Base button 6",287,275),
                BasePoint("Base button 7",240,306),BasePoint("Base button 8",287,306),
                BasePoint("Base button 16",562,275),BasePoint("Base button 17",515,275),
                BasePoint("Base button 18",562,306),BasePoint("Base button 19",515,306)
            ]),
            new View(key,"Base · Axes and dials","SolRBase",[
                BasePoint("Stick X",380,272,"Axis"),BasePoint("Stick Y",423,272,"Axis"),BasePoint("Throttle",402,357,"Axis"),
                BasePoint("Encoder · 9",250,329),BasePoint("Encoder · 10",252,355),BasePoint("Encoder · 11",273,346),
                BasePoint("Selector · 20",526,358),BasePoint("Selector · 21",535,368),
                BasePoint("Selector · 22",550,368),BasePoint("Selector · 23",559,356)
            ])
        };
    }).ToArray();

    private static Point BasePoint(string label,double x,double y,string kind="Button") =>
        P(label,(x-176)/453,(y-145)/360,kind);
}
