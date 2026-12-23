using Keen.VRage.Library.Mathematics;

namespace SE2VkbHosas;

// Grid-local bounds. Only a single block may carry the outgoing connector flag.
// Group boxes are probes, never a reason to exempt contact with the station.
internal readonly record struct DockPart(Vector3 Min, Vector3 Max, bool Connector = false)
{
    internal Vector3 Center => (Min + Max) * .5f;
    internal Vector3 Half => (Max - Min) * .5f;
    internal bool Valid => float.IsFinite(Min.LengthSquared()) && float.IsFinite(Max.LengthSquared()) &&
        Max.X > Min.X && Max.Y > Min.Y && Max.Z > Min.Z;
}

internal enum DockContact { Clear, Receiver, Blocked, Unverified }

internal static class DockHull
{
    private const int MaxQueries = 192;

    // This exception only applies at the matching faces, never at another
    // point on the same grid or to a box that also includes other blocks.
    internal static bool MovingOffPort(Vector3D delta, Vector3D sweep, Vector3D normal, double fraction,
        bool released=false)
    {
        double length=sweep.Length();
        if (!(length>0 && Vector3D.Dot(sweep,normal)>=length*.9999)) return false;
        bool initial=fraction is < 0 or > 1 || double.IsNaN(fraction) || fraction*length<=.001;
        // Unlock can shift the pivots while the faces are still touching.
        // Only relax the pivot test for existing contact on the exact pair.
        if (released && initial && delta.LengthSquared()<=.30*.30) return true;
        return delta.LengthSquared()<=.15*.15 && (initial || fraction*length<=.15);
    }

    internal static bool AtMatingFace(bool shipConnector, bool stationConnector, Vector3D portDelta,
        Vector3D sweep, double fraction) =>
        shipConnector && stationConnector && fraction is >= 0 and <= 1 &&
        (portDelta - sweep * fraction).LengthSquared() <= .15 * .15;

    // Split only the branches reporting a possible station hit. A sweep of a
    // group covers every enclosed block for the entire translation, so clear
    // branches can be retired together. Reuse the work buffer on the next scan.
    internal static DockContact Refine(Span<DockPart> parts, Func<DockPart,DockContact> probe, out int queries)
    {
        queries = 0;
        int connectors = 0;
        foreach (ref readonly var part in parts)
        {
            if (!part.Valid) return DockContact.Unverified;
            if (part.Connector) connectors++;
        }
        if (connectors != 1) return DockContact.Unverified;
        return Visit(parts, probe, ref queries, 0);
    }

    private static DockContact Visit(Span<DockPart> parts, Func<DockPart,DockContact> probe,
        ref int queries, int depth)
    {
        if (queries >= MaxQueries || depth > 32) return DockContact.Unverified;
        var envelope = parts[0];
        for (int i = 1; i < parts.Length; i++)
            envelope = new(Vector3.Min(envelope.Min,parts[i].Min),Vector3.Max(envelope.Max,parts[i].Max));
        queries++;
        var hit = probe(envelope);
        if (hit != DockContact.Receiver || parts.Length == 1) return hit;

        Vector3 size = envelope.Max - envelope.Min;
        int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        float middle = Coordinate(envelope.Center,axis);
        int split = 0;
        for (int i=0; i<parts.Length; i++)
        {
            if (Coordinate(parts[i].Center,axis) >= middle) continue;
            (parts[split],parts[i]) = (parts[i],parts[split]);
            split++;
        }
        // Nested or very uneven bounds can have coincident centers.
        if (split == 0 || split == parts.Length) split = parts.Length / 2;
        var left = Visit(parts[..split],probe,ref queries,depth+1);
        return left == DockContact.Clear ? Visit(parts[split..],probe,ref queries,depth+1) : left;
    }

    private static float Coordinate(Vector3 value,int axis) =>
        axis==0 ? value.X : axis==1 ? value.Y : value.Z;
}
