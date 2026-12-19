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
        Func<Vector3D, double, (DEntity, Vector3D, double)[]> survey = (start, range) =>
            Nearby(start,range).Select(a => (a.Body,a.Center,a.Radius)).ToArray();
        AppDomain.CurrentDomain.SetData("KrazyIvan.SE2OCS.Asteroids.1", active ? survey : null);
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
