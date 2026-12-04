namespace VkbHosasControl;

internal static class WheelAndPedalViews
{
    private static Point P(string label,double x,double y,string kind="Button",HatLayout hat=HatLayout.Unspecified)
        => new(label,label,x,y,kind,Hat:hat);
    private static Point Axis(string label,double x,double y) => P(label,x,y,"Axis");
    private static Point Dpad(double x,double y) => P("Directional pad",x,y,"HatControl",HatLayout.EightWay);
    private static View Pedals(string model,string photo,params Point[] points) => new(model,"Pedals",photo,points);
    private static readonly string[] LogitechWheels = ["WheelG29","WheelG920","WheelG923PS","WheelG923Xbox"];

    private static View G923(bool playstation)
    {
        var key = playstation ? "WheelG923PS" : "WheelG923Xbox";
        return new View(key,"Wheel",key,[
            Axis("Steering",.50,.07),Dpad(.317,.412),
            P(playstation?"Square":"X",.65,.414),P(playstation?"Triangle":"Y",.684,.365),
            P(playstation?"Circle":"B",.724,.415),P(playstation?"Cross":"A",.684,.456),
            P("Left paddle",.225,.316),P("Right paddle",.776,.316),
            P("View button",.329,.521),P(playstation?"Options button":"Menu button",.665,.523),
            P(playstation?"L3 button":"Left stick button",.272,.597),P(playstation?"R3 button":"Right stick button",.727,.597),
            P("Increase setting",.367,.636),P("Decrease setting",.361,.678),
            P("Dial clockwise",.645,.635),P("Dial counterclockwise",.617,.681),P("Dial select",.632,.657),
            P(playstation?"PS button":"Xbox button",.498,playstation?.75:.714)
        ]);
    }

    public static readonly View[] All =
    [
        new("WheelG29","Wheel","WheelG29",[
            Axis("Steering",.50,.17),Dpad(.378,.41),
            P("Square",.594,.417),P("Triangle",.623,.384),P("Circle",.641,.417),P("Cross",.62,.445),
            P("Left paddle",.323,.376),P("Right paddle",.684,.376),
            P("Inner left face button · 8",.394,.491),P("Inner right face button · 7",.607,.491),
            P("Lower left face button · 12",.358,.54),P("Lower right face button · 11",.646,.54),
            P("Increase setting",.417,.575),P("Decrease setting",.416,.607),
            P("Dial clockwise",.604,.576),P("Dial counterclockwise",.566,.598),P("Dial select",.581,.586),
            P("Center strip upper button · 9",.50,.612),P("Center strip middle button · 10",.50,.64),
            P("Center strip lower button · 25",.50,.669)
        ]),
        new("WheelG920","Wheel","WheelG920",[
            Axis("Steering",.50,.17),Dpad(.378,.41),
            P("X",.603,.414),P("Y",.618,.382),P("B",.639,.411),P("A",.62,.445),
            P("Left paddle",.323,.376),P("Right paddle",.684,.376),
            P("View button",.395,.491),P("Menu button",.606,.491),P("Left stick button",.358,.541),
            P("Right stick button",.646,.541),P("Xbox button",.50,.626)
        ]),
        G923(true),G923(false),
        ..LogitechWheels.Select(key => Pedals(key,"LogiDrivingPedals",
            Axis("Clutch",.30,.44),Axis("Brake",.45,.36),Axis("Accelerator",.61,.24))),
        ..new[]{"AceCollection","AceFlight","AceInterceptor"}.Select(key => Pedals(key,key,
            Axis("Left brake",.10,.44),Axis("Right brake",.90,.44),Axis("Rudder",.50,.29))),
        Pedals("AceTorq","AceTorq",Axis("Rudder",.51,.47)),
        Pedals("LogiFlightPedals","LogiFlightPedals",Axis("Rudder",.51,.51),
            Axis("Left toe brake",.34,.13),Axis("Right toe brake",.84,.27))
    ];
}
