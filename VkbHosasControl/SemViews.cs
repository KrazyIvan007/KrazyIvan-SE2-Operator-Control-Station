namespace VkbHosasControl;

internal static class SemViews
{
    private readonly record struct Anchor(int X,int Y);
    private static Point At(string key,string label,Anchor anchor,string kind="Button",InputId? known=null,bool legacy=false) =>
        new(key,label,anchor.X/600d,anchor.Y/600d,kind,known,Legacy:legacy);

    public static readonly View[] All =
    [
        .. Layout("Face","SemSide",
            [(new(278,203),new(278,231),new(278,261)),(new(336,203),new(336,231),new(336,261))],
            [new(195,422),new(185,412),new(186,399),new(196,388)],new(230,416),
            [new(435,394),new(435,417),new(435,443)],new(438,419),
            [new(419,226),new(429,233),new(441,243),new(455,251)],new(438,236),
            [new(178,205),new(178,257),new(271,327),new(317,327),new(363,327),new(210,327),new(324,414)]),
        .. Layout("Front angle","SemFront",
            [(new(239,224),new(250,231),new(264,242)),(new(274,201),new(288,211),new(303,224))],
            [new(314,409),new(297,396),new(291,378),new(295,361)],new(342,369),
            [new(468,269),new(480,287),new(489,309)],new(480,292),
            [new(347,132),new(361,124),new(378,116),new(394,110)],new(368,125),
            [new(169,248),new(198,270),new(311,275),new(343,260),new(370,243),new(268,300),new(398,343)]),
        .. Layout("Side angle","SemAngle",
            [(new(322,214),new(309,225),new(289,239)),(new(360,228),new(349,241),new(331,254))],
            [new(146,338),new(137,324),new(138,311),new(165,293)],new(173,323),
            [new(324,363),new(313,383),new(301,392)],new(314,385),
            [new(389,211),new(404,218),new(419,229),new(436,240)],new(415,227),
            [new(255,183),new(229,201),new(251,263),new(281,275),new(317,291),new(209,247),new(241,360)])
    ];

    private static IEnumerable<View> Layout(string name,string photo,(Anchor Up,Anchor Push,Anchor Down)[] rockers,
        Anchor[] modes,Anchor selector,Anchor[] gear,Anchor gearAxis,Anchor[] flaps,Anchor flapsAxis,Anchor[] buttons)
    {
        var points = new List<Point>();
        for (var index=0;index<rockers.Length;index++)
        {
            var (up,push,down)=rockers[index];
            var key=index == 0 ? "Upper rocker" : "Lower rocker";
            var label=$"SW{index+1}";
            points.Add(At(key+" up",label+" · up",up));
            points.Add(At(key+" press",label+" · center press",push));
            points.Add(At(key+" down",label+" · down",down));
            points.Add(At(key,label+" · previously detected input",push,legacy:true));
        }
        string[] keys=["A1","A2","B1","B2","B3","Red button","C switch"];
        string[] labels=["A1","A2","B1","B2","B3","START","C1"];
        for (var index=0;index<buttons.Length;index++)
            points.Add(At(keys[index],labels[index],buttons[index],
                known: keys[index]=="B1" ? new("left","Button","43") : null));
        yield return new("sem",name,photo,points.ToArray());

        points.Clear();
        for (var index=0;index<modes.Length;index++)
            points.Add(At($"Mode {index+1}",$"Mode selector · {index+1}",modes[index]));
        string[] gearPositions=["up","center","down"];
        for (var index=0;index<gear.Length;index++)
            points.Add(At("Gear "+gearPositions[index],"Landing gear · "+gearPositions[index],gear[index]));

        points.Add(At("Gear axis","Landing gear · analog mode",gearAxis,"Axis"));
        points.Add(At("Mode selector","Mode selector · previously detected input",selector,legacy:true));
        points.Add(At("Gear lever","Landing gear · previously detected input",gearAxis,"Any",legacy:true));
        yield return new("sem",name+" · Gear and mode",photo,points.ToArray(),ShowCustom:false);

        points.Clear();
        for (var index=0;index<flaps.Length;index++)
            points.Add(At($"Flaps position {index+1}",$"Flaps · detent {index+1}",flaps[index]));
        points.Add(At("Flaps axis","Flaps · analog mode",flapsAxis,"Axis"));
        points.Add(At("Flaps lever","Flaps · previously detected input",flapsAxis,"Any",legacy:true));

        yield return new("sem",name+" · Flaps",photo,points.ToArray(),ShowCustom:false);
    }
}