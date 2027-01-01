using System.Runtime.CompilerServices;
using System.Text.Json;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Characters.Damage;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Physics.Character;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.BlockOctrees;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.VRage.Library.Definitions;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Game.Components.Models;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Colliders;
using Keen.VRage.Physics.Data;
using Keen.VRage.Physics.Geometry;
using SE2Core;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.MechanicalBlocks.Wheels;

namespace SE2DamageMfd.Game;

internal static partial class Hooks
{
    // Value-type wire vertices avoid allocating one object for every corner and triangle vertex.
    private readonly record struct RadarVertex(double X,double Y,double Elevation);
    private readonly record struct FpsBlock(string Category, RadarVertex[] Corners, bool Mobile, bool Damaged,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        RadarVertex[][]? Shape);
    private sealed record FpsBody(string Category, Vector3D[] Corners, bool Mobile, bool Damaged, Vector3D[][]? Shape=null);
    private sealed record FpsConveyor(GroundStaticPoint Start, GroundStaticPoint End, double Radius, bool Isolated,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? Device=null);
    private sealed record ConveyorSegment(Vector3D Start, Vector3D End, double Radius, bool Isolated, string? Device=null);
    private sealed record FpsGrid(WorldTransform Transform, (string Category, Vector3D Min, Vector3D Max, bool Damaged)[] Blocks,
        Vector3D[] AccessPoints, ConveyorSegment[] Conveyors, Vector3D[][] DetailedFaces, Vector3D[][] DamagedFaces,
        (Vector3D Position, string Label)[] StoragePoints, bool Mobile, FpsBody[] Equipment);
    private sealed record FpsShape(Vector3D[][] Faces);
    private static readonly ConditionalWeakTable<IPhysicsCollider, FpsShape> FpsShapes = new();
    private static readonly FpsVolumeScan FpsVoxels = new();
    private static readonly FpsSurfaceScan FpsSurface = new();
    private static string FpsRadarPath => Path.Combine(Path.GetDirectoryName(Telemetry)!, "fps-radar.json");
    // A single writer publishes only the current camera transform. Odd sequence means in progress.
    private static System.IO.MemoryMappedFiles.MemoryMappedViewAccessor? poseView;
    private static System.IO.MemoryMappedFiles.MemoryMappedFile? poseFile;
    private static long poseSequence, poseRetry;
    private static double nextPose;
    private static void WritePose(WorldTransform pose,int range,bool seated,long now)
    {
        if(!OperatingSystem.IsWindows() || now<poseRetry)return;
        try
        {
            if(poseView==null)
            {
                poseFile??=System.IO.MemoryMappedFiles.MemoryMappedFile.CreateOrOpen(
                    "SE2OCS.FpsPose.v1."+Environment.ProcessId,64);
                poseView=poseFile.CreateViewAccessor(0,64);
            }
            var v=poseView;
            var p=pose.Position;var q=pose.Orientation;
            v.Write(0,++poseSequence);
            Thread.MemoryBarrier();
            v.Write(8,now);v.Write(16,p.X);v.Write(24,p.Y);v.Write(32,p.Z);
            v.Write(40,(float)q.X);v.Write(44,(float)q.Y);v.Write(48,(float)q.Z);v.Write(52,(float)q.W);
            v.Write(56,seated?-range:range);
            Thread.MemoryBarrier();
            v.Write(0,++poseSequence);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or PlatformNotSupportedException or ArgumentException)
        {
            poseRetry=now+5000;
            poseSequence+=poseSequence&1;
        }
    }
    private static double nextFpsFrame;
    private static long lastFpsRoom;
    private static int fpsWriting, fpsRange, fpsRate;
    private static int fpsPayloadLimit=MaxStreamHz;
    private static int PayloadLimit(long bytes,int previous)
    {
        // Limit repeated projection/encoding of large room scans, with hysteresis at each boundary.
        if(bytes>=480*1024 || previous==10 && bytes>=380*1024) return 10;
        if(bytes>=180*1024 || previous<=15 && bytes>=140*1024) return 15;
        return MaxStreamHz;
    }
    private static Entity? fpsCharacter;
    private sealed record FpsProjectileHit(Entity Character, Vector3D SourceDirection, long At);
    private static FpsProjectileHit? fpsProjectileHit;
    // Used only by the single frame writer.
    private static FpsBody[] mergedBlocks = [];
    private static Vector3D[] mergedAccessPoints = [];
    private static (Vector3D Position, string Label)[] mergedStoragePoints = [];
    private static ConveyorSegment[] conveyorRoutes = [];
    private static Vector3D[][] detailedFaces = [];
    private static Vector3D[][] mobileFaces = [];
    private static Vector3D[][] damagedFaces = [], damagedMobileFaces = [];
    private static FpsGridOcclusion? gridOcclusion;
    private static void DeclareFpsHitIndicator()
    {
        Feature.Define("FPS Radar incoming fire indicator", feature =>
            feature.Postfix(typeof(CharacterHitReceiverComponent), nameof(CharacterHitReceiverComponent.OnProjectileHitReceived),
                typeof(Hooks), nameof(ObserveFpsProjectileHit)));
    }

    private static void ObserveFpsProjectileHit(CharacterHitReceiverComponent __instance, Vector3 __1, float __2)
    {
        if (__2 <= 0 || Volatile.Read(ref fpsCharacter) is not { } character || character != __instance.Entity) return;
        var direction = (Vector3D)__1;
        double lengthSquared = direction.LengthSquared();
        if (!double.IsFinite(lengthSquared) || lengthSquared < 1e-5) return;
        Volatile.Write(ref fpsProjectileHit, new(character, -Vector3D.Normalize(direction), Environment.TickCount64));
    }

    // SE2's GroundVelocity is relative to the supporting surface. Deck motion,
    // turning in place, pushing on a wall and drifting must not drive the legs.
    private static double FpsWalkingSpeed(bool grounded, double inputSquared, double across, double backward)
    {
        if (!grounded || !double.IsFinite(inputSquared) || inputSquared <= .0001) return 0;
        double speed = Math.Sqrt(across*across + backward*backward);
        if (!double.IsFinite(speed) || speed < .12) return 0;
        return backward > Math.Abs(across) ? -speed : speed;
    }

    private static bool FpsFrameDue(long now, int hertz)
    {
        int rate = Math.Clamp(hertz, 5, Volatile.Read(ref fpsPayloadLimit));
        if (rate == fpsRate && now < Math.Round(nextFpsFrame)) return false;

        // Keep fractional deadlines for rates such as 30 Hz. Skip missed frames after a stall.
        nextFpsFrame = NextMotion(now, rate == fpsRate ? nextFpsFrame : 0, rate);
        fpsRate = rate;
        return true;
    }

    private static void PublishFpsRadar(int range, int hertz, bool hideSeated, long now)
    {
        if (hertz <= 0 || range is < 10 or > 100 || range % 10 != 0)
        {
            fpsRate = 0;
            if (fpsRange != 0) ResetFpsRadar();
            return;
        }
        // Keep a fractional, high-resolution phase. A late pump must not shift
        // every following deadline. Never enqueue catch-up work on the game thread.
        double clockMs=System.Diagnostics.Stopwatch.GetTimestamp()*(1000d/System.Diagnostics.Stopwatch.Frequency);
        bool motionDue=clockMs+.75>=nextPose;
        bool scanDue=Volatile.Read(ref fpsWriting)==0 && FpsFrameDue(now,hertz);
        if(!motionDue && !scanDue)return;
        var client = Sessions.Client;
        if (client == null)
        {
            if (fpsRange != 0) ResetFpsRadar();
            return;
        }
        var seat = ReadOccupiedSeat();
        if (hideSeated && seat != null)
        {
            if (fpsRange != 0) ResetFpsRadar();
            return;
        }
        var controller = client.SessionComponents.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerController;
        Entity? character = null;
        if (controller != null)
            foreach (var item in controller.IterateControllables())
                if (item.Entity.TryGet<CharacterComponent>() != null)
                {
                    character = item.Entity;
                    break;
                }
        var anchor = seat?.Entity ?? character;
        if (anchor == null || (seat == null && character?.TryGet<CharacterLifeComponent>()?.IsAlive == false))
        {
            ResetFpsRadar();
            return;
        }
        if (fpsCharacter != anchor)
        {
            ResetFpsRadar();
            fpsCharacter = anchor;
        }
        if (fpsRange != range)
        {
            // Keep the inner grid samples while the range-dependent terrain and tile passes restart.
            fpsRange = range;
            ResetFpsScans();
        }
        var pose = anchor.Data.GetWorldTransform();
        if(motionDue)
        {
            double period=1000d/Math.Clamp(hertz,5,MaxStreamHz);
            nextPose=(clockMs-nextPose>=period || nextPose>clockMs+period ? clockMs : nextPose)+period;
            WritePose(pose,range,seat!=null,now);
        }
        if(!scanDue)return;
        var origin = pose.Position;
        var eye = seat == null ? CharacterComponent.GetEyePosition(anchor) : origin;
        var inverse = Quaternion.Inverse(pose.Orientation);
        GroundStaticPoint Project(Vector3D world)
        {
            var local = Vector3D.Transform(world - origin, inverse);
            return new(local.X, -local.Z, local.Y);
        }
        RadarVertex Vertex(Vector3D world)
        {
            var local=Vector3D.Transform(world-origin,inverse);
            return new(Math.Round(local.X,4),Math.Round(-local.Z,4),Math.Round(local.Y,4));
        }
        RadarVertex[] ProjectFace(Vector3D[] face)
        {
            var points=new RadarVertex[face.Length];
            for(int i=0;i<face.Length;i++) points[i]=Vertex(face[i]);
            return points;
        }
        RadarVertex[][] Surfaces(Vector3D[][] faces)
        {
            var projected=new RadarVertex[faces.Length][];
            for(int i=0;i<faces.Length;i++) projected[i]=ProjectFace(faces[i]);
            return projected;
        }
        if (lastFpsRoom == 0 || now - lastFpsRoom >= 90)
        {
            CaptureFpsBlocks(origin, eye, range, now);
            lastFpsRoom = now;
        }
        // Spread the 20 Hz physics budget over more frames without doubling raycasts.
        double scanFraction = Math.Min(1, 20d / fpsRate);
        var surrounding = FpsVoxels.Scan(eye, origin, pose.Orientation, range, Project, scanFraction, out bool interior);
        // Parallel height probes start inside rock at tunnel walls. They
        // can return the far side of a mountain instead of the passage.
        var surface = interior ? null : FpsSurface.Scan(origin, pose.Orientation, range, Project, scanFraction);
        if (interior) FpsSurface.Reset();
        var rooms = roomFrames;
        var tires = new List<FpsBody>();
        // Tire colliders live outside the block octree. Sample actual suspension and steering.
        foreach(var wheel in (Sessions.Server ?? client).GetEntitiesOfType<DrivingWheelComponent>())
        {
            if(wheel.TryGet<WheelColliderComponent>() is not {} collider) continue;
            var wt=wheel.Data.GetWorldTransform();
            double radius=collider.WheelRadius;
            if(!(radius>0 && radius<100) || (wt.Position-origin).LengthSquared()>(range+radius)*(range+radius))continue;
            var center=Vector3D.Zero;
            double half=radius*.36;
            int axis=0;
            if(wheel.Data.TryGet<BoundingBoxData>(out var bounds))
            {
                var ext=(Vector3D)(bounds.BoundingBox.Max-bounds.BoundingBox.Min)*.5;
                double width=Math.Min(ext.X,Math.Min(ext.Y,ext.Z));
                if(width>0 && width<radius)
                {
                    center=(Vector3D)(bounds.BoundingBox.Max+bounds.BoundingBox.Min)*.5;
                    half=width;
                    axis=ext.Y==width?1:ext.Z==width?2:0;
                }
            }
            var size=new Vector3D(axis==0?half:radius,axis==1?half:radius,axis==2?half:radius);
            tires.Add(new("Wheel"+axis,GroundStaticGrids.Corners(wt,center-size,center+size),true,false));
        }
        bool seated = seat != null;
        // Sample the character on the simulation thread. Thrust is a translation
        // command, never inferred from world velocity, turning or moving decks.
        double walkingSpeed = 0;
        var movement = seated ? null : anchor.TryGet<CharacterMovementComponent>();
        bool jetpack = movement?.CurrentMovementState == CharacterMovementState.Jetpack;
        GroundStaticPoint? jetInput = null;
        if (jetpack && !movement!.IsJetpackFuelDepleted)
        {
            if (anchor.Data.TryGet<CharacterMovementComponent.JetpackModeData>(out var mode) && mode.IsBoosting)
                jetInput = new(0,1,0);
            else if (anchor.Data.TryGet<ControlData>(out var flight))
            {
                var v = flight.Movement;
                double magnitude = v.X*v.X + v.Y*v.Y + v.Z*v.Z;
                if (double.IsFinite(magnitude) && magnitude > .0025)
                    jetInput = new(v.X, -v.Z, v.Y);
            }
        }
        else if (movement?.CurrentMovementState == CharacterMovementState.Ground &&
            anchor.Data.TryGet<CharacterPhysicsState>(out var physics) && anchor.Data.TryGet<ControlData>(out var control))
        {
            var relative = Vector3D.Transform(new Vector3D(physics.GroundVelocity),inverse);
            walkingSpeed = FpsWalkingSpeed(physics.State == CharacterState.OnGround && physics.Supported,
                control.Movement.X*control.Movement.X + control.Movement.Z*control.Movement.Z, relative.X, relative.Z);
        }
        var captured = DateTimeOffset.UtcNow;
#if SE2_PLAYTEST
        var nearbyPlayers = CaptureFpsPlayers(origin, range, Project);
#endif
        GroundStaticPoint? incomingFire = null;
        if (!seated && Volatile.Read(ref fpsProjectileHit) is { } impact &&
            impact.Character == anchor && now - impact.At is >= 0 and < 1600)
        {
            var heading = Vector3D.Transform(impact.SourceDirection, inverse);
            incomingFire = new(heading.X, -heading.Z, heading.Y);
        }
        Volatile.Write(ref fpsWriting, 1);
        _ = Task.Run(() =>
        {
            try
            {
                var nearbyVoxels = surrounding();
                var voxels = surface == null ? nearbyVoxels : FpsVoxelMesh.Combine(surface(), [], nearbyVoxels, range);
                if (!ReferenceEquals(rooms, mergedRooms))
                {
                    var geometry = RoomGeometry(rooms).ToArray();
                    mergedBlocks = geometry.SelectMany(grid => grid.Blocks
                        .GroupBy(block => (block.Category, block.Damaged))
                        .SelectMany(category => DockingGeometry.Merge(category.Select(block => (block.Min, block.Max)).ToList())
                            .Select(box => new FpsBody(category.Key.Category, GroundStaticGrids.Corners(grid.Transform, box.Min, box.Max), grid.Mobile, category.Key.Damaged)))
                        .Concat(grid.Equipment))
                        .ToArray();
                    mergedAccessPoints = geometry.SelectMany(grid => grid.AccessPoints).ToArray();
                    mergedStoragePoints = geometry.SelectMany(grid => grid.StoragePoints).ToArray();
                    conveyorRoutes = geometry.SelectMany(grid => grid.Conveyors).ToArray();
                    detailedFaces = geometry.Where(grid => !grid.Mobile).SelectMany(grid => grid.DetailedFaces).ToArray();
                    mobileFaces = geometry.Where(grid => grid.Mobile).SelectMany(grid => grid.DetailedFaces).ToArray();
                    damagedFaces = geometry.Where(grid => !grid.Mobile).SelectMany(grid => grid.DamagedFaces).ToArray();
                    damagedMobileFaces = geometry.Where(grid => grid.Mobile).SelectMany(grid => grid.DamagedFaces).ToArray();
                    gridOcclusion = new FpsGridOcclusion(mergedBlocks.Where(b=>b.Shape==null).Select(block => block.Corners),
                        [.. detailedFaces, .. mobileFaces, .. damagedFaces, .. damagedMobileFaces,
                            ..mergedBlocks.SelectMany(b=>b.Shape ?? [])]);
                    mergedRooms = rooms;
                }
                if (!seated && gridOcclusion != null)
                    voxels = gridOcclusion.Visible(voxels, eye, origin, pose.Orientation);
                var blocks = tires.Concat(mergedBlocks).Where(block => WithinScan(block.Corners, origin, range)).Select(block =>
                    new FpsBlock(block.Category, ProjectFace(block.Corners), block.Mobile, block.Damaged,
                        block.Shape==null ? null : Surfaces(block.Shape))).ToArray();
                var accessPoints = mergedAccessPoints.Where(point => (point - origin).LengthSquared() <= range * range)
                    .Select(Project).ToArray();
                var storagePoints = mergedStoragePoints.Where(point => (point.Position - origin).LengthSquared() <= Math.Min(range, 30) * Math.Min(range, 30))
                    .Select(point => new { Position = Project(point.Position), point.Label }).ToArray();
                // RoomGeometry already checked each owning block. An elbow or a
                // long run can intersect the scan with both ports outside it.
                var conveyors = conveyorRoutes.Select(route =>
                    new FpsConveyor(Project(route.Start), Project(route.End), route.Radius, route.Isolated, route.Device)).ToArray();
                string destination = FpsRadarPath;
                string temporary = destination + "." + Environment.ProcessId + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                // Stream through the serializer's pooled buffer instead of creating a large byte[] per frame.
                using(var output=new FileStream(temporary,FileMode.Create,FileAccess.Write,FileShare.None,32768))
                {
                    JsonSerializer.Serialize(output,new
                {
                    ProcessId = Environment.ProcessId, CapturedUtc = captured,
                    Range = range, Seated = seated, WalkingSpeed = walkingSpeed,
                    Jetpack = jetpack, JetInput = jetInput, Voxels = voxels, Blocks = blocks, AccessPoints = accessPoints,
                    Conveyors = conveyors, DetailedFaces = Surfaces(detailedFaces), MobileFaces = Surfaces(mobileFaces),
                    DamagedFaces = Surfaces(damagedFaces), DamagedMobileFaces = Surfaces(damagedMobileFaces),
                    IncomingFire = incomingFire, StoragePoints = storagePoints,
#if SE2_PLAYTEST
                    Players = nearbyPlayers,
#endif
                    Pose = new { origin.X, origin.Y, origin.Z, Qx = pose.Orientation.X, Qy = pose.Orientation.Y,
                        Qz = pose.Orientation.Z, Qw = pose.Orientation.W }
                    });
                    Volatile.Write(ref fpsPayloadLimit,PayloadLimit(output.Position,fpsPayloadLimit));
                }
                PublishMotionFile(temporary,destination);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            finally { Volatile.Write(ref fpsWriting, 0); }
        });
    }

    private static void ResetFpsRadar()
    {
        Volatile.Write(ref fpsPayloadLimit,MaxStreamHz);
        nextPose=0;
        poseView?.Dispose();
        poseView=null;
        poseFile?.Dispose();
        poseFile=null;
        fpsRange = 0;
        fpsCharacter = null;
        Volatile.Write(ref fpsProjectileHit, null);
        fpsWide.Clear();
        fpsRooms.Clear();
        roomFrames = [];
        nextRoom = 0;
        nextWide = 0;
        ResetFpsScans();
    }

    private static void ResetFpsScans()
    {
        lastFpsRoom = 0;
        FpsVoxels.Reset();
        FpsSurface.Reset();
    }

    private static bool WithinScan(Vector3D[] corners, Vector3D origin, int range)
    {
        // The box's bounding sphere conservatively keeps sections that cross the scan edge.
        var center = (corners[0] + corners[7]) * .5;
        double reach = range + (corners[7] - center).Length();
        return (center - origin).LengthSquared() <= reach * reach;
    }

    private static void CaptureFpsBlocks(Vector3D origin, Vector3D eye, int range, long now)
    {
        var session = Sessions.Server ?? Sessions.Client;
        if (session == null) { fpsRooms.Clear(); fpsWide.Clear(); roomFrames = []; return; }
        var grids = new List<(WorldTransform Transform, Vector3D Local, BlockOctreeComponent Storage, double Distance,
            bool Static, Vector3D Min, Vector3D Max)>();
        double squared = range * range;
        foreach (var entity in session.GetEntitiesOfType<CubeGridComponent>())
        {
            // Projected plans have their own source and bounds. Only read a physical
            // grid's materialized block octree, even when it hosts an attached plan.
            if (entity.TryGet<GridPhysicsComponent>() is not { } physics ||
                entity.TryGet<ProjectionSourceComponent>() != null ||
                !entity.Data.TryGet<BoundingBoxData>(out var gridBounds) ||
                entity.TryGet<BlockOctreeComponent>() is not { } storage) continue;
            var transform = entity.Data.GetWorldTransform();
            var local = Vector3D.Transform(origin - transform.Position, Quaternion.Inverse(transform.Orientation));
            var closest = Vector3D.Min(Vector3D.Max(local, (Vector3D)gridBounds.BoundingBox.Min),
                (Vector3D)gridBounds.BoundingBox.Max);
            double distance = (local - closest).LengthSquared();
            if (distance <= squared)
                grids.Add((transform, local, storage, distance,
                    physics.GridMotionType == BodyArgs.Motion.Static,
                    (Vector3D)gridBounds.BoundingBox.Min, (Vector3D)gridBounds.BoundingBox.Max));
        }
        var nearest = grids.OrderBy(grid => grid.Distance).ToArray();
        int stationIndex = Array.FindIndex(nearest, grid => grid.Static);
        var ordered = (stationIndex >= 16 ? nearest.Take(15).Append(nearest[stationIndex]) : nearest.Take(16)).ToArray();
        var activeRooms = new Dictionary<BlockOctreeComponent, RoomScan>();
        var activeWide = new Dictionary<BlockOctreeComponent, RoomScan>();
        foreach (var grid in ordered)
        {
            var localEye = Vector3D.Transform(eye - grid.Transform.Position, Quaternion.Inverse(grid.Transform.Orientation));
            if (grid.Distance <= 100)
            {
                if (!fpsRooms.TryGetValue(grid.Storage, out var room)) room = new RoomScan();
                room.Mobile = !grid.Static;
                room.Position(grid.Storage, grid.Transform, grid.Local, localEye, grid.Min, grid.Max);
                activeRooms.Add(grid.Storage, room);
            }
            if (range > 10)
            {
                if (!fpsWide.TryGetValue(grid.Storage, out var wide)) wide = new RoomScan();
                wide.Mobile = !grid.Static;
                wide.Range = range;
                wide.Position(grid.Storage, grid.Transform, grid.Local, localEye, grid.Min, grid.Max);
                activeWide.Add(grid.Storage, wide);
            }
        }
        fpsRooms = activeRooms;
        fpsWide = activeWide;
        AdvanceRooms(now);
    }

    // Structural glass kind IDs in both editions. A cabinet named "Window" is not glass.
    private static readonly HashSet<Guid> AngledPanes = [
        new("a12ce318-3b23-49ea-9853-babf1a7a85f4"), new("7e5f9f0b-9c0f-47f9-8bca-95347666c619"),
        new("1d089384-f52e-4be1-ae4e-957509f5a223"), new("d2ab652c-5a06-4fdd-b970-f54134acf167"),
        new("a9a8d431-86e3-4c28-bbb7-3e5d11535a95"), new("355678a7-f674-492a-8fda-aa40a9d22deb"),
        new("0fe6d22e-109e-4713-8d09-393951fe99d7"), new("e6d3ac4d-99a4-4c80-bd7f-1f1587dffab0"),
        new("5ccbe099-140e-45cf-8f60-3ec87772290c"), new("aad5fbba-0149-4d1f-8f78-8dff428753e8"),
        new("0cecf4d2-80fb-44c5-94fd-8e787d9436a4"), new("14215ff2-b16e-4f60-bcd2-ab74c8370cac"),
        new("ff06169b-8b6f-4923-903d-d6559d88e8eb"), new("f19638da-16e1-40cd-8505-aa8cdef63bfa"),
        new("97639361-f4db-40d7-ae09-153be7f0bd3c") ];
    internal static bool IsAngledPane(CubeBlockComponent block) =>
        block.Definition.BlockKind?.Guid is Guid kind && AngledPanes.Contains(kind);

    private sealed record PaneScan(Guid Definition,Vector3D Min,Vector3D Max,Vector3D[][] Faces);
    private static readonly ConditionalWeakTable<CubeBlockComponent,PaneScan> PaneScans=new();

    // Keep measured grid-local vertices, never world-space points from an earlier ship pose.
    // An unloaded/replaced block cannot supply another block's pane.
    internal static Vector3D[][] PaneFaces(CubeBlockComponent block,Vector3D min,Vector3D max,
        Func<Vector3D,Vector3D> local)
    {
        if(PaneScans.TryGetValue(block,out var old))
        {
            if(old.Definition==block.Definition.Guid && old.Min==min && old.Max==max) return old.Faces;
            PaneScans.Remove(block);
        }
        var faces=ReadRadarBlockFaces(block,192,true);
        foreach(var face in faces)
            for(int i=0;i<face.Length;i++) face[i]=local(face[i]);
        if(faces.Length!=0 && block.BuildProgress>=1f && faces.All(face=>face.All(p=>
            (Vector3D.Min(Vector3D.Max(p,min),max)-p).LengthSquared()<.01)))
            PaneScans.AddOrUpdate(block,new PaneScan(block.Definition.Guid,min,max,faces));
        return faces;
    }

    internal static Vector3D[][] ReadRadarBlockFaces(CubeBlockComponent block, int capacity, bool allowRead)
    {
        if (capacity <= 0 || block.Entity.TryGet<ModelComponent>() is not { Collider: { } collider } model) return [];
        if (!FpsShapes.TryGetValue(collider, out var shape))
        {
            if (!allowRead) return [];
            shape = FpsShapes.GetValue(collider, static candidate =>
            {
                try { return ReadShape(candidate); }
                catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException)
                {
                    return new FpsShape([]);
                }
            });
        }
        if (shape.Faces.Length == 0 || shape.Faces.Length > capacity) return [];
        var pose = model.Entity.Data.GetWorldTransform();
        return shape.Faces.Select(face => face.Select(point => WorldTransform.Transform(point, pose)).ToArray()).ToArray();
    }

    private static FpsShape ReadShape(IPhysicsCollider collider)
    {
        if (collider.GetNumberOfVertices() is <= 0 or > 192) return new([]);
        using var mesh = new SimpleGeometry();
        var bounds = collider.GetBoundingBox(Quaternion.Identity);
        collider.AppendGeometry(mesh, in bounds);
        if (mesh.Triangles.Count is <= 0 or > 192 || mesh.Vertices.Count == 0) return new([]);
        var points = new Vector3D[mesh.Vertices.Count];
        int index = 0;
        foreach (var point in mesh.Vertices) points[index++] = new(point.X, point.Y, point.Z);
        if (points.Any(point => !double.IsFinite(point.LengthSquared()))) return new([]);
        var min = points.Aggregate((a, b) => Vector3D.Min(a, b));
        var max = points.Aggregate((a, b) => Vector3D.Max(a, b));
        // Rectangular colliders are already covered by the merged block renderer.
        bool allAtCorners = points.All(p => AtEnd(p.X, min.X, max.X) && AtEnd(p.Y, min.Y, max.Y) && AtEnd(p.Z, min.Z, max.Z));
        if (allAtCorners && points.Select(p => (p.X > (min.X + max.X) * .5,
                p.Y > (min.Y + max.Y) * .5, p.Z > (min.Z + max.Z) * .5)).Distinct().Count() == 8)
            return new([]);
        var faces = new List<Vector3D[]>();
        foreach (var triangle in mesh.Triangles)
            if ((uint)triangle.V0 < points.Length && (uint)triangle.V1 < points.Length && (uint)triangle.V2 < points.Length)
                faces.Add([points[triangle.V0], points[triangle.V1], points[triangle.V2]]);
        return new(faces.ToArray());

        static bool AtEnd(double value, double min, double max) =>
            Math.Abs(value - min) < .001 || Math.Abs(value - max) < .001;
    }

    // The network answers connectivity. It cannot supply the geometry of a line:
    // SE2's ordinary lines have no subgraph to translate a dummy to a node ID.
    private static bool IsolatedConveyor(ConveyorComponent? conveyor)
    {
        if (conveyor is not { IsRegistered:true } || conveyor.ConveyorSystem is not { } system ||
            !system.ConveyorGraph.TryGetNodeIndices(conveyor.DEntity,out var nodes) ||
            nodes==null || nodes.Count==0) return false;
        var graph=system.ConveyorGraph;
        foreach (int index in nodes)
        {
            var node=graph.GetNode(index);
            if (graph.TryGetLinkedConveyorSystem(index)!=null ||
                node.Edges!=null && node.Edges.Keys.Any(other=>graph.GetNode(other).Owner!=node.Owner)) return false;
        }
        return true;
    }

    private static ConveyorSegment[] ReadConveyorRoute(CubeBlockComponent block, WorldTransform grid,
        Vector3D center, out bool isolated, string? device=null, Vector3D min=default, Vector3D max=default)
    {
        var conveyor=block.Entity.TryGet<ConveyorComponent>();
        isolated=device==null && IsolatedConveyor(conveyor);
        var model=conveyor?.Model ?? block.Entity.TryGet<ModelComponent>();
        if (model==null || !DefinitionManager.Instance.TryGetConfiguration<ConveyorSystemConfiguration>(out var config))
            return [];
        var world=model.Entity.Data.GetWorldTransform();
        var inverse=Quaternion.Inverse(grid.Orientation);
        var ports=new List<(Vector3D Point,double Radius)>(6);
        foreach (var type in config.PipeableDummies)
        foreach (var dummy in model.GetDummies(type))
        {
            var absolute=WorldTransform.Transform((Vector3D)dummy.GetMatrix().Translation,world);
            var point=Vector3D.Transform(absolute-grid.Position,inverse);
            if ((point-center).LengthSquared()<.000001 || ports.Any(p=>(p.Point-point).LengthSquared()<.000001)) continue;
            double radius=Math.Clamp(Math.Max(dummy.Scale.X,Math.Max(dummy.Scale.Y,dummy.Scale.Z))*.36,.075,.45);
            ports.Add((point,radius));
        }
        if(device==null) return ConveyorBranches(center,ports,isolated);
        // Short inward sockets normal to the measured face. Never invent an
        // internal through-route between separate inventories on a machine.
        var sockets=new List<ConveyorSegment>(ports.Count);
        foreach(var port in ports)
        {
            var p=port.Point;
            var delta=p-center;
            var edge=(max-min)*.5;
            double x=Math.Abs(Math.Abs(delta.X)-edge.X),y=Math.Abs(Math.Abs(delta.Y)-edge.Y),
                z=Math.Abs(Math.Abs(delta.Z)-edge.Z);
            if(!double.IsFinite(delta.LengthSquared()) || Math.Min(x,Math.Min(y,z))>.12) continue;
            Vector3D inward=x<=y && x<=z ? new(-Math.Sign(delta.X)*edge.X,0,0)
                : y<=z ? new(0,-Math.Sign(delta.Y)*edge.Y,0) : new(0,0,-Math.Sign(delta.Z)*edge.Z);
            double length=Math.Sqrt(inward.LengthSquared());
            if(length>.001) sockets.Add(new(p,p+inward*Math.Min(.85,Math.Max(.18,port.Radius*2)/length),port.Radius,false,device));
        }
        return sockets.ToArray();
    }

    private static ConveyorSegment[] ConveyorBranches(Vector3D center,
        List<(Vector3D Point,double Radius)> ports, bool isolated)
    {
        if (ports.Count==2 && (ports[0].Point+ports[1].Point-center*2).LengthSquared()<.0001 &&
            Math.Abs(ports[0].Radius-ports[1].Radius)<.001)
            return [new(ports[0].Point,ports[1].Point,ports[0].Radius,isolated)];
        // Keep every branch, including size transitions and distinct subgraph
        // nodes on a sorter. These segments describe the physical path only.
        return ports.Select(p=>new ConveyorSegment(center,p.Point,p.Radius,isolated)).ToArray();
    }
}
