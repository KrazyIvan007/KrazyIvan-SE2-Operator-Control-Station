using Keen.VRage.Library.Mathematics;

namespace SE2VkbHosas;

// A bounded search through the ship's free space. A point enters the frontier
// only after a continuous translation from a reached point has been proven.
// No assumptions about voxel shape, grid ownership, or what counts as a door.
internal sealed class HullSearch
{
    private sealed record Node(Vector3D At, Node? Parent, double Travel);
    private readonly PriorityQueue<Node,double> open = new();
    private readonly HashSet<(int,int,int)> reached = new();
    private readonly Vector3D from, target;
    private readonly Vector3D[] steps;
    private readonly double cell, range;
    private Node best;
    private int expanded;
    internal bool Complete { get; private set; }
    internal int Expanded => expanded;

    internal HullSearch(Vector3D start,Vector3D goal,Vector3D up,double hull,int pass=0)
    {
        from=start;
        target=goal;
        // Alternate finely spaced searches for a narrow entrance with wider
        // sweeps around the edge of a large deck. Vary the bearing each pass.
        double scale=(pass%4) switch { 1=>.35, 2=>1.2, 3=>.85, _=>.60 };
        cell=Math.Clamp(hull*scale,1,pass==0 ? 16 : 32);
        range=(goal-start).Length()+Math.Clamp(15*hull,80,350);
        up=Vector3D.Normalize(up);
        var x=Vector3D.Normalize(Vector3D.Cross(up,Math.Abs(up.Y)<.9 ? Vector3D.UnitY : Vector3D.UnitX));
        double angle=pass*2.399963229728653;
        x=x*Math.Cos(angle)+Vector3D.Cross(up,x)*Math.Sin(angle);
        var z=Vector3D.Cross(up,x);
        steps=[x*cell,-x*cell,up*cell,-up*cell,z*cell,-z*cell];
        best=new(start,null,0);
        Add(best);
    }

    private (int,int,int) Key(Vector3D at)
    {
        var p=(at-from)*(2/cell);
        return ((int)Math.Round(p.X),(int)Math.Round(p.Y),(int)Math.Round(p.Z));
    }

    private void Add(Node node)
    {
        double distance=(node.At-target).Length();
        if (!reached.Add(Key(node.At))) return;
        open.Enqueue(node,distance+node.Travel*.32);
        if (distance<(best.At-target).Length()) best=node;
    }

    // Use the last clear point before a wall as a second search origin, so
    // even a long approach leaves most probes available to find an opening.
    private Node Advance(Node node,Func<Vector3D,Vector3D,bool> clear)
    {
        var line=target-node.At;
        double lo=0,hi=line.Length();
        if (hi<.2) return node;
        var dir=line/hi;
        for (int i=0;i<14 && hi-lo>.15;i++)
        {
            double mid=(hi+lo)*.5;
            if (clear(node.At,node.At+dir*mid)) lo=mid;
            else hi=mid;
        }
        return lo>.3 ? new(node.At+dir*lo,node,node.Travel+lo) : node;
    }

    // Called in small batches while stopped, never in a loop waiting on SE2.
    internal void Step(Func<Vector3D,Vector3D,bool> clear)
    {
        if (Complete) return;
        if (expanded>=900 || !open.TryDequeue(out var node,out _))
        {
            best=Advance(best,clear);
            Complete=true;
            return;
        }
        expanded++;
        double gap=(node.At-target).Length();
        if (gap<.1 || clear(node.At,target))
        {
            best=gap<.1 ? node : new(target,node,node.Travel+gap);
            Complete=true;
            return;
        }
        if (expanded==1)
        {
            Add(Advance(node,clear));
            // A diagonal opening may have no free axial step at all.
            for(int i=-1;i<=1;i++)
            for(int j=-1;j<=1;j++)
            for(int k=-1;k<=1;k++)
            {
                if (Math.Abs(i)+Math.Abs(j)+Math.Abs(k)<2) continue;
                var delta=steps[0]*i+steps[2]*j+steps[4]*k;
                var next=node.At+delta;
                if(clear(node.At,next)) Add(new(next,node,delta.Length()));
            }
        }
        foreach (var delta in steps)
        {
            var next=node.At+delta;
            if ((next-from).Length()>range || reached.Contains(Key(next)) || !clear(node.At,next)) continue;
            // Eliminate a corner only when the actual shortcut also fits.
            var parent=node.Parent is { } prev && (next-prev.At).LengthSquared()>.01 &&
                clear(prev.At,next) ? prev : node;
            Add(new(next,parent,parent.Travel+(next-parent.At).Length()));
        }
    }

    internal Vector3D[]? Result(bool requireExact)
    {
        if (!Complete || best.Parent==null || requireExact && (best.At-target).Length()>.1) return null;
        var reverse=new List<Vector3D>();
        for (var step=best; step.Parent!=null; step=step.Parent) reverse.Add(step.At);
        reverse.Reverse();
        return reverse.ToArray();
    }
}
