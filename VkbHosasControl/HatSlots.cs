namespace VkbHosasControl;

internal enum HatLayout { Unspecified, TwoWayClick, FourWayClick, EightWay, MiniStick, AnalogClick, TwoWayHorizontalClick, FourWay }

internal static class HatSlots
{
    public static readonly (string Key,string Label,int Angle)[] Directions =
    [
        ("north","↑  North",0), ("northeast","↗  North-east",4500), ("east","→  East",9000),
        ("southeast","↘  South-east",13500), ("south","↓  South",18000), ("southwest","↙  South-west",22500),
        ("west","←  West",27000), ("northwest","↖  North-west",31500)
    ];

    public static bool HasCenter(Point point) => point.Hat is not (HatLayout.EightWay or HatLayout.FourWay);
    public static bool HasAnalog(Point point) => point.Hat is HatLayout.MiniStick or HatLayout.AnalogClick or HatLayout.Unspecified;
    public static IEnumerable<(string Key,string Label,int Angle)> DirectionsFor(Point point) => point.Hat switch
    {
        HatLayout.TwoWayClick => Directions.Where(direction => direction.Angle % 18000 == 0),
        HatLayout.TwoWayHorizontalClick => Directions.Where(direction => direction.Angle % 18000 == 9000),
        HatLayout.FourWayClick or HatLayout.FourWay => Directions.Where(direction => direction.Angle % 9000 == 0),
        HatLayout.AnalogClick => [],
        _ => Directions
    };

    public static Point Part(Point point,string key,string kind) => point with
    {
        Key = point.Key + "/hat/" + key, Label = point.Label + " · " + key, Kind = kind, Known = null
    };
    public static bool IsHat(Point point) => point.Hat != HatLayout.Unspecified || point.Kind == "HatControl" ||
        point.Label.Contains("hat",StringComparison.OrdinalIgnoreCase);
}
