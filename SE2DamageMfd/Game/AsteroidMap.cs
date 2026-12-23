using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.Game2.Simulation.WorldObjects.Tools.Voxels;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Extensions;
using Keen.VRage.Voxels.Components;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Voxels.Storage;
using SE2Core;

namespace SE2DamageMfd.Game;

internal sealed record GroundRock(float[] Points,int[] Indices, bool Partial = false, string? Body = null, WorldPosition? Marker = null)
{
    // Reuse only measured faces. Share coincident vertices for shading without
    // bridging gaps or implying the entire volume was scanned.
    internal static GroundRock? FromHits(GroundStaticPoint[][] hits)
    {
        var vertices = new Dictionary<GroundStaticPoint,int>();
        var indices = new List<int>(hits.Length*3);
        foreach (var face in hits)
        {
            if (face.Length!=3) continue;
            foreach (var point in face)
            {
                if (!vertices.TryGetValue(point,out int index))
                    vertices.Add(point,index=vertices.Count);
                indices.Add(index);
            }
        }
        if (indices.Count==0) return null;
        var points = new float[vertices.Count*3];
        foreach (var (point,index) in vertices)
        {
            points[index*3]=(float)point.X;
            points[index*3+1]=(float)point.Y;
            points[index*3+2]=(float)point.Elevation;
        }
        return new(points,indices.ToArray(),true);
    }
}

internal sealed class AsteroidMap
{
    // Copy at most one small density field per update. The worker handles
    // only managed samples. Never pass game storage to a background thread.
    private sealed record Deposit(Vector3D Position, string Name, float OreFraction);
    private sealed record Mesh(AsteroidSurface[] Levels, Deposit[] Hints, long Updated);
    private string?[]? oreNames;
    private readonly Dictionary<DEntity,Mesh> cache = new();
    private DEntity[] nearby=[];
    private Task<Mesh>? pending;
    private DEntity reading;
    private long nextScan, nextRead, nextLog;
    private double lastRange;
    private string source = "none";
    private Vector3D origin;

    internal void Reset()
    {
        nearby=[];
        oreNames=null;
        cache.Clear();
        pending=null;
        nextScan=nextRead=nextLog=0;
        lastRange=0;
    }

    internal GroundRock[] Capture(Vector3D position,double range,Func<Vector3D,GroundStaticPoint> project,List<GroundTarget> targets)
    {
        long now=Environment.TickCount64;
        try
        {
            if (pending is { IsCompleted:true } ready)
            {
                pending=null;
                cache[reading]=ready.GetAwaiter().GetResult();
            }
            bool due=pending==null && now>=nextRead &&
                nearby.Any(id=>!cache.TryGetValue(id,out var m) || now-m.Updated>=3500);
            if (due || now>=nextScan || range!=lastRange || (position-origin).LengthSquared()>range*range*.01)
            {
                origin=position;
                lastRange=range;
                nextScan=now+400;
                // No native component is retained across frames or world unloads.
                var current=LoadedAsteroid.Nearby(position,range)
                    .OrderBy(r => (r.Center-position).Length()-r.Radius).Take(16).ToArray();
                nearby=current.Select(r=>r.Body).ToArray();
                source=current.Length==0 ? "none" :
                    string.Join(",", current.Select(r=>r.Volume.GetType().Name).Distinct());
                foreach (var id in cache.Keys.ToArray())
                    if (!nearby.Contains(id)) cache.Remove(id);
                if (pending==null && now>=nextRead)
                    foreach (var rock in current)
                    {
                        if (cache.TryGetValue(rock.Body,out var m) && now-m.Updated<3500) continue;
                        nextRead=now+65;
                        reading=rock.Body;
                        try { pending=Read(rock,now); }
                        catch (Exception error)
                        {
                            // A single streamed-out chunk cannot hide its neighbours.
                            cache[reading]=new Mesh([],[],now);
                            if (now>=nextLog) Log.Write($"Topo volume unavailable: {error.Message}");
                            nextLog=now+5000;
                        }
                        break;
                    }
            }
        }
        catch (Exception ex)
        {
            if (now>=nextLog) Log.Write($"Topo asteroid scan unavailable: {ex.Message}");
            nextLog=now+5000;
            nextRead=nextScan=now+500;
            nearby=[];
            return [];
        }
        var result=new List<GroundRock>();
        int vertices=0;
        // Reserve a representation of every in-range body before spending
        // the remaining vertex budget on detail, nearest first.
        var visible=new List<(DEntity Body,Mesh Entry)>();
        int reserved=0;
        bool InRange(Vector3D v) => (v-position).LengthSquared()<=range*range;
        foreach (var id in nearby)
        {
            if (!cache.TryGetValue(id,out var entry) || entry.Levels.Length==0 ||
                !entry.Levels[0].Points.Any(InRange)) continue;
            visible.Add((id,entry));
            reserved+=entry.Levels[^1].Points.Length;
        }
        foreach (var (body,entry) in visible)
        {
            reserved-=entry.Levels[^1].Points.Length;
            var mesh=entry.Levels.FirstOrDefault(m=>vertices+reserved+m.Points.Length<=8000 && m.Points.Any(InRange))
                ?? entry.Levels.Last(m=>m.Points.Any(InRange));
            var points=new float[3*mesh.Points.Length];
            int index=0;
            foreach (var world in mesh.Points)
            {
                var v=project(world);
                points[index++]=(float)v.X;
                points[index++]=(float)v.Y;
                points[index++]=(float)v.Elevation;
            }
            vertices+=mesh.Points.Length;
            foreach (var hint in entry.Hints)
            {
                if (!InRange(hint.Position)) continue;
                var at=project(hint.Position);
                targets.Add(new(at.X,at.Y,at.Elevation,"Ore","Sample",hint.Name,$"rock/{result.Count}",hint.OreFraction));
            }
            // Anchor the marker on the approach side of the highest-detail
            // surface, independent of the displayed LOD or later pilot motion.
            var anchor=entry.Levels[0].Points.MinBy(p=>(p-position).LengthSquared());
            result.Add(new(points,mesh.Indices,Body:body.ToString(),Marker:new(anchor.X,anchor.Y,anchor.Z)));
        }
        if (now>=nextLog)
        {
            nextLog=now+10000;
            Log.Write($"Topo space: loaded={nearby.Length}, mapped={result.Count}, vertices={vertices}, range={range:F0} m, storage={source}, hints={targets.Count}.");
        }
        return result.ToArray();
    }

    private Task<Mesh> Read(LoadedAsteroid rock,long now)
    {
        var size=rock.Volume.Storage.Size;
        int level=0;
        while ((Math.Max(size.X,Math.Max(size.Y,size.Z))>>level)>32) level++;
        int step=1<<level;
        var cells=new Vector3I(size.X/step,size.Y/step,size.Z/step);
        if (Math.Min(cells.X,Math.Min(cells.Y,cells.Z))<2)
            return Task.FromResult(new Mesh([],[],now));
        var names=oreNames??=OreNames();
        byte[]? materials=names.Length>0 ? new byte[cells.X*cells.Y*cells.Z] : null;
        byte[] samples;
        try { samples=Sample(rock,cells,level,materials); }
        catch (Exception) when (materials!=null)
        {
            materials=null;
            samples=Sample(rock,cells,level,null);
        }
        var corner=rock.Volume.StorageToWorldPosition(Vector3I.Zero);
        var x=rock.Volume.StorageToWorldPosition(new Vector3I(step,0,0))-corner;
        var y=rock.Volume.StorageToWorldPosition(new Vector3I(0,step,0))-corner;
        var z=rock.Volume.StorageToWorldPosition(new Vector3I(0,0,step))-corner;
        var first=corner+(x+y+z)*(.5-.5/step);
        return Task.Run(() =>
        {
            var surface=AsteroidSurface.Build(samples,cells);
            if (surface.Indices.Length==0) return new Mesh([],[],now);
            Vector3D World(Vector3D p)=>first+x*p.X+y*p.Y+z*p.Z;
            var levels=new[] { surface, surface.Reduce(2), surface.Reduce(4), surface.Reduce(8) }
                .Distinct().ToArray();
            foreach (var levelMesh in levels)
                for (int i=0;i<levelMesh.Points.Length;i++)
                    levelMesh.Points[i]=World(levelMesh.Points[i]);
            var hints=materials==null ? [] : AsteroidSurface.FindDeposits(samples,materials,cells,names)
                .Select(d=>new Deposit(World(d.Position),d.Name,d.OreFraction)).ToArray();
            return new Mesh(levels,hints,now);
        });
    }

    private static string?[] OreNames()
    {
#if !SE2_PLAYTEST
        // The local Single Player simulation can supply coarse material samples.
        // Multiplayer uses the pilot's actual ore-detector contacts exclusively.
        if (Sessions.Server==null) return [];
        try
        {
            var names=new string?[256];
            var processor=DefinitionManager.Instance.GetPostProcessor<VoxelMaterialGameDefinitionPostProcessor>();
            foreach (var material in DefinitionManager.Instance.GetDefinitionsOfType<OreDetectorComponentDefinition>()
                .SelectMany(definition=>definition.DetectableOreMaterials).Distinct())
            {
                var item=processor.Get(material)?.YieldType;
                if (item!=null && item.Type==ItemTypes.Ore && material.Index!=byte.MaxValue)
                    names[material.Index]=item.DisplayName.EvaluateText();
            }
            int count=names.Count(n=>!string.IsNullOrWhiteSpace(n));
            Log.Write($"Topo material survey: {count} detectable ore variants.");
            return count>0 ? names : [];
        }
        catch (Exception error) { Log.Write($"Topo material survey unavailable: {error.Message}"); }
#endif
        return [];
    }

    internal static byte[] Sample(LoadedAsteroid rock, Vector3I cells, int level,byte[]? materials)
    {
        var flags=materials==null ? StorageDataTypeFlags.Content : StorageDataTypeFlags.ContentAndMaterial;
        using var buffer = StorageData.Create(cells, flags, "OCS asteroid relief");
        ref var data = ref buffer.Value;
        rock.Volume.ReadRange(ref data, flags, level, Vector3I.Zero,
            cells - new Vector3I(1), false);
        var density = new byte[cells.X*cells.Y*cells.Z];
        for (int z=0,i=0; z<cells.Z; z++)
        for (int y=0; y<cells.Y; y++)
        for (int x=0; x<cells.X; x++)
        {
            density[i]=data.Content(x,y,z);
            if (materials!=null) materials[i]=data.Material(x,y,z);
            i++;
        }
        return density;
    }
}
