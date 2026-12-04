namespace VkbHosasControl;

internal static class ScgViews
{
    private static Point Control(string key,string label,double x,double y,string kind="Button",HatLayout hat=HatLayout.Unspecified)
        => new(key,label,x/300,y/300,kind,Hat:hat);

    public static string Key(bool gunfighter,bool left,bool premium) =>
        (gunfighter ? "Gunfighter" : "Evo") + (left ? "L" : "R") + (premium ? "P" : "S");

    public static readonly View[] All = (from gunfighter in new[]{false,true}
                                         from left in new[]{true,false}
                                         from premium in new[]{false,true}
                                         from view in Create(gunfighter,left,premium)
                                         select view).ToArray();

    private static IEnumerable<View> Create(bool gunfighter,bool left,bool premium)
    {
        var key = Key(gunfighter,left,premium);
        var hand = left ? "L" : "R";
        var photo = "SCG" + hand + (premium ? "P" : "S");
        Point A1(bool ministick) => Control("A1",ministick ? "A1 / ministick" : "A1 / four-way hat",
            left ? 175 : 119,63,hat:ministick ? HatLayout.MiniStick : HatLayout.FourWayClick);
        Point C1(bool hat) => Control("C1",hat ? "C1 / thumb hat" : "C1 / thumb button",
            left ? 119 : 182,151,hat:hat ? HatLayout.FourWayClick : HatLayout.Unspecified);
        Point[] Face(bool ministick) => [
            A1(ministick),
            Control("A2","A2 / red button",left ? 181 : 112,89),
            Control("A3","A3 / center hat",left ? 153 : 140,83,hat:HatLayout.FourWayClick),
            Control("A4","A4 / outer hat",left ? 130 : 161,59,hat:HatLayout.FourWayClick),
            Control("Twist","Grip twist",left ? 139 : 153,246,"Axis")
        ];
        yield return new View(key,"Grip face",photo+"1",Face(premium));
        yield return new View(key,"Thumb side",photo+"4",[C1(premium)]);
        var trigger = new List<Point>
        {
            Control("Trigger1","Main trigger · first stage",left ? 157 : 148,138),
            Control("Trigger2","Main trigger · second stage",left ? 157 : 148,151),
            Control("B1","B1 / side button",left ? 194 : 107,105),
            Control("D1","D1 / pinky button",left ? 142 : 165,221)
        };
        yield return new View(key,"Trigger and rear",photo+"6",trigger.ToArray());
        if (premium)
        {
            yield return new View(key,"Rapid-fire trigger",photo+"4",[
                Control("RapidPush","Rapid-fire trigger · push",left ? 218 : 80,126),
                Control("RapidPull","Rapid-fire trigger · pull",left ? 219 : 78,135)
            ]);
            // The Premium box includes a swappable A1 hat module and C1 button module.
            yield return new View(key,"Grip face · alternate A1 hat","SCG"+hand+"S1",Face(false));
            yield return new View(key,"Thumb side · alternate C1 button","SCG"+hand+"S4",[C1(false)]);
        }
        yield return gunfighter
            ? new View(key,"Base","GunfighterBase",[
                Control("BaseX","Stick X",170.5,128,"Axis"),
                Control("BaseY","Stick Y",182.5,134.5,"Axis")
            ])
            : new View(key,"Base","EvoBase",[
                Control("BaseX","Stick X",150,103,"Axis"),
                Control("BaseY","Stick Y",175,103,"Axis"),
                Control("BaseF2","F2 / left base button",69,125),
                Control("BaseF1","F1 / center base button",99,129),
                Control("BaseF3","F3 / right base button",128,135),
                Control("SwitchUp","SW1 / switch up",48,167),
                Control("SwitchDown","SW1 / switch down",45,181),
                Control("Throttle","Throttle wheel",74,178,"Axis"),
                Control("EncoderUp","EN1 / clockwise",108,178),
                Control("EncoderDown","EN1 / counterclockwise",104,193)
            ]);
    }
}
