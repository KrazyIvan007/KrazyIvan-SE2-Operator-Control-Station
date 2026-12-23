using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Voxels.Components;
using SE2Core;

namespace SE2DamageMfd.Game;

// Only loaded client voxels. Physics near a moving ship can be streamed in
// later than the asteroid itself. Never treat a planet as a transit rock.
internal readonly record struct LoadedAsteroid(DEntity Body, VoxelStorageComponentBase Volume,
    Vector3D Center, double Radius)
{
    internal static void Share(bool active)
    {
        // A storage cube can be substantially larger than the rock. Bound the
        // occupied cells for routing, independently of any open radar display.
        // Cache only values for the lifetime of this session, never SE2 objects.
        var cache = new Dictionary<DEntity,(Vector3D Origin,double Size,Vector3D Center,double Radius,long Until)>();
        Func<Vector3D, double, (DEntity, Vector3D, double)[]> survey = (start, range) =>
        {
            long now=Environment.TickCount64;
            var result=new List<(DEntity,Vector3D,double)>();
            bool sampled=false;
            foreach (var rock in Nearby(start,range).OrderBy(a=>(a.Center-start).Length()-a.Radius))
            {
                bool known=cache.TryGetValue(rock.Body,out var entry) && entry.Origin==rock.Center &&
                    entry.Size==rock.Radius && entry.Until>now;
                if (!known && !sampled)
                {
                    sampled=true;
                    try
                    {
                        var bound=rock.OccupiedBound();
                        entry=(rock.Center,rock.Radius,bound.Center,bound.Radius,now+5000);
                    }
                    catch (Exception)
                    {
                        // Storage may stream out during a read. Retain the
                        // whole volume as an obstacle until the next attempt.
                        entry=(rock.Center,rock.Radius,rock.Center,rock.Radius,now+2000);
                    }
                    cache[rock.Body]=entry;
                    known=true;
                }
                result.Add(known ? (rock.Body,entry.Center,entry.Radius) : (rock.Body,rock.Center,rock.Radius));
            }
            if (cache.Count>128)
                foreach (var id in cache.Where(p=>p.Value.Until<=now).Select(p=>p.Key).ToArray()) cache.Remove(id);
            return result.ToArray();
        };
        AppDomain.CurrentDomain.SetData("KrazyIvan.SE2OCS.Asteroids.1", active ? survey : null);
    }

    private (Vector3D Center,double Radius) OccupiedBound()
    {
        var size=Volume.Storage.Size;
        int level=0;
        while ((Math.Max(size.X,Math.Max(size.Y,size.Z))>>level)>32) level++;
        int step=1<<level;
        if (size.X%step!=0 || size.Y%step!=0 || size.Z%step!=0) return (Center,Radius);
        var cells=new Vector3I(size.X/step,size.Y/step,size.Z/step);
        var density=AsteroidMap.Sample(this,cells,level,null);
        var corner=Volume.StorageToWorldPosition(Vector3I.Zero);
        var x=Volume.StorageToWorldPosition(new Vector3I(step,0,0))-corner;
        var y=Volume.StorageToWorldPosition(new Vector3I(0,step,0))-corner;
        var z=Volume.StorageToWorldPosition(new Vector3I(0,0,step))-corner;
        var first=corner+(x+y+z)*(.5-.5/step);
        double farthest=-1;
        for (int k=0,i=0;k<cells.Z;k++)
        for (int j=0;j<cells.Y;j++)
        for (int h=0;h<cells.X;h++,i++)
            if (density[i]!=0)
                farthest=Math.Max(farthest,(first+x*h+y*j+z*k-Center).LengthSquared());
        // Include all nonzero samples, plus a full cell diagonal for coarse
        // sampling. The independent swept hull cast remains mandatory.
        double bound=Math.Sqrt(farthest)+(x+y+z).Length();
        return (Center, bound>0 && bound<Radius ? bound : Radius);
    }

    internal static IEnumerable<LoadedAsteroid> Nearby(Vector3D start, double range)
    {
        if (Sessions.Client is not { } client) yield break;
        var seen = new HashSet<DEntity>();
        // SE2's asteroid generator creates ProceduralVoxelStorageComponent.
        // Enumerate the other non-planet stores as well for placed and edited bodies.
        foreach (var entity in client.GetEntitiesOfType<ProceduralVoxelStorageComponent>()
            .Concat(client.GetEntitiesOfType<VoxelOctreeStorageComponent>())
            .Concat(client.GetEntitiesOfType<VoxelStorageComponent>())
            .Concat(client.GetEntitiesOfType<SimpleVoxelStorageComponent>())
            .Concat(client.GetEntitiesOfType<DynamicVoxelStorageComponent>()))
        {
            if (!seen.Add(entity.DEntity) || entity.TryGet<VoxelPlanetComponent>() != null) continue;
            foreach (var component in entity.Components)
            {
                if (component is not VoxelStorageComponentBase voxel || voxel.Storage is not { } storage) continue;
                var size = storage.Size;
                if (size.X <= 0 || size.Y <= 0 || size.Z <= 0) continue;
                var a = voxel.StorageToWorldPosition(Vector3I.Zero);
                var b = voxel.StorageToWorldPosition(size);
                var center = (a+b)*.5;
                double radius = (a-b).Length()*.5;
                if (radius > 0 && double.IsFinite(radius) &&
                    (center-start).LengthSquared() <= (range+radius)*(range+radius))
                    yield return new(entity.DEntity, voxel, center, radius);
            }
        }
    }
}
