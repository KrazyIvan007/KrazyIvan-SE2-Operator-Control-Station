namespace SE2VkbHosas;

internal sealed record HeadDeadZone(double Left = 0, double Right = 0, double Up = 0, double Down = 0,
    bool LockHorizontal = false, bool LockVertical = false)
{
    public const double MaxDegrees=45;

    public (float Yaw,float Pitch) Apply(double yaw,double pitch)
        => (Shape(yaw,Left,Right,85),Shape(pitch,Down,Up,65));

    private static float Shape(double angle,double negative,double positive,double limit)
    {
        if (!double.IsFinite(angle)) return 0;
        var threshold=angle<0?negative:positive;
        threshold=double.IsFinite(threshold)?Math.Clamp(threshold,0,MaxDegrees):0;
        var magnitude=Math.Max(0,Math.Min(limit,Math.Abs(angle))-threshold);
        return (float)Math.CopySign(magnitude*limit/(limit-threshold),angle);
    }
}
