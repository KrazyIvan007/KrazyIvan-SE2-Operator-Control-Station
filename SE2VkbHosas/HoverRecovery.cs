using Keen.VRage.Library.Mathematics;

namespace SE2VkbHosas;

// Maximum sustained acceleration, in grid space. Boost and braking thrust
// cannot be counted on for a hover. SE2 stores the negative components signed.
internal readonly record struct HoverLift(Vector3D Positive, Vector3D Negative, double Gravity)
{
    internal static HoverLift FromThrust(Vector3 positive, Vector3 negative, double mass, double gravity)
    {
        static Vector3D Magnitudes(Vector3 v) => new(Math.Abs(v.X), Math.Abs(v.Y), Math.Abs(v.Z));
        return new(Magnitudes(positive) / mass, Magnitudes(negative) / mass, gravity);
    }

    internal bool Valid => Gravity > .01 &&
        double.IsFinite(Gravity + Positive.LengthSquared() + Negative.LengthSquared());

    // Each axis must supply its own share of gravity, without lateral drift.
    // Ignore only roundoff from the two seat/grid transforms.
    private bool Supports(double value, double positive, double negative) =>
        Math.Abs(value) < .00001 || (value > 0 ? positive : negative) > (Gravity + .2) * Math.Abs(value);

    internal bool CanHold(Vector3D up) => Valid && Math.Abs(up.LengthSquared() - 1) < .0001 &&
        Supports(up.X, Positive.X, Negative.X) && Supports(up.Y, Positive.Y, Negative.Y) &&
        Supports(up.Z, Positive.Z, Negative.Z);

    // The farthest corner of the six-direction thrust envelope provides
    // the most lift. Break ties toward the current attitude to avoid flips.
    private Vector3D Strongest(Vector3D up)
    {
        static double Best(double p, double n, double here) => p > n || p == n && here >= 0 ? p : -n;
        var best = new Vector3D(Best(Positive.X, Negative.X, up.X), Best(Positive.Y, Negative.Y, up.Y),
            Best(Positive.Z, Negative.Z, up.Z));
        return best.LengthSquared() > 0 ? Vector3D.Normalize(best) : Vector3D.Zero;
    }

    // On the shortest turn each component is a sinusoid with at most one
    // interior extremum. Check that peak as well as both endpoints.
    internal bool SafeArc(Vector3D a, Vector3D b)
    {
        if (!CanHold(a) || !CanHold(b)) return false;
        double dot = Math.Clamp(Vector3D.Dot(a, b), -1, 1);
        if (dot < -.99999) return false; // Must select a turn plane first.
        if (dot > .99999999) return true;
        double sin = Math.Sqrt(1 - dot * dot);
        var lift = this;
        bool Safe(double x, double y, double p, double n)
        {
            double initial = y - dot * x, final = dot * y - x;
            if (initial * final >= 0) return true;
            double peak = Math.Sqrt(x*x + initial*initial / (sin*sin));
            return lift.Supports(initial > 0 ? peak : -peak, p, n);
        }
        return Safe(a.X, b.X, Positive.X, Negative.X) && Safe(a.Y, b.Y, Positive.Y, Negative.Y)
            && Safe(a.Z, b.Z, Positive.Z, Negative.Z);
    }

    private static readonly Vector3D[] Sides =
        [Vector3D.UnitX, -Vector3D.UnitX, Vector3D.UnitZ, -Vector3D.UnitZ, Vector3D.UnitY, -Vector3D.UnitY];

    internal HoverPlan Plan(Vector3D up, Vector3D cockpitUp)
    {
        if (!Valid || Math.Abs(up.LengthSquared() - 1) > .0001 ||
            !double.IsFinite(up.LengthSquared() + cockpitUp.LengthSquared()) ||
            Math.Abs(cockpitUp.LengthSquared() - 1) > .0001) return default;
        bool level = CanHold(cockpitUp);
        var target = level ? cockpitUp : Strongest(up);
        if (!CanHold(target)) return default;
        bool supported = CanHold(up);
        double dot = Vector3D.Dot(up, target);
        if (supported ? SafeArc(up, target) : dot > -.99999)
            return new(target, null, level, false);

        // Inverted ships have no unique shortest axis. Prefer the most
        // capable intermediate side, including when already losing altitude.
        Vector3D? via = null;
        double score = -1;
        foreach (var side in Sides)
        {
            if (Math.Abs(Vector3D.Dot(side, up)) > .9999 || Math.Abs(Vector3D.Dot(side, target)) > .9999)
                continue;
            if (supported && (!SafeArc(up, side) || !SafeArc(side, target))) continue;
            double lift = Math.Max(Vector3D.Dot(side, Positive), -Vector3D.Dot(side, Negative));
            if (lift > score) { score = lift; via = side; }
        }
        // Don't leave a viable hover for a turn through an unsupported axis.
        if (via == null) return new(up, null, false, true);
        return new(target, via, level, false);
    }
}

internal readonly record struct HoverPlan(Vector3D Target, Vector3D? Via, bool Level, bool Stay)
{
    internal bool Valid => Target.LengthSquared() > .99;
    internal Vector3D Aim => Via ?? Target;

    // When falling, the intermediate axis is only needed to break the
    // 180-degree tie. Don't slow down halfway through an emergency flip.
    internal bool PastVia(Vector3D up, bool supported) => Via.HasValue &&
        (Vector3D.Dot(up, Aim) > .9998 || !supported && Vector3D.Dot(up, Target) > -.9999);
}

internal static class HoverRecovery
{
    internal static bool InAir(double gravity, double density) =>
        double.IsFinite(gravity + density) && gravity > .01 && density > 0;

    // Both vectors are expressed in the grid frame. Rotate the selected lift
    // direction onto world up without requesting a turn about the horizon normal.
    internal static Vector3D Rate(Vector3D target, Vector3D up, Vector3D spin, out double angle)
    {
        var axis = Vector3D.Cross(target, up);
        double length = axis.Length();
        angle = Math.Atan2(length, Vector3D.Dot(target, up));
        var correction = length > .000001 ? axis * (Math.Min(.55, angle * 1.15) / length) : Vector3D.Zero;
        var damped = correction - spin * .48;
        return damped / Math.Max(1, damped.Length() / .55);
    }

    internal static FlightTurn CockpitTurn(Vector3D rate, double angle) =>
        new((float)rate.X, (float)-rate.Y, angle * (180 / Math.PI), (float)-rate.Z);
}
