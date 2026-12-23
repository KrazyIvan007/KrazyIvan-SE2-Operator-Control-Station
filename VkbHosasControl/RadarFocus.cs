using System.Windows;
using WpfPoint=System.Windows.Point;

namespace VkbHosasControl;

internal sealed partial class GroundRadarView
{
    private WpfPoint? dockFocus, mapFocus;
    private OrbitPoint? orbitPivot;
    private WpfPoint MapCenter => new(ActualWidth/2,ActualHeight*(latest is {Altitude:null} ? .52 : .47));

    private OrbitProjection DockingProjection(DockingSnapshot frame)
    {
        double width = Math.Max(1, ActualWidth - 24);
        double height = Math.Max(1, ActualHeight - 56);
        double yawCos = Math.Cos(dockingYaw), yawSin = Math.Sin(dockingYaw);
        double pitchCos = Math.Cos(dockingPitch), pitchSin = Math.Sin(dockingPitch);
        double Ahead(Vertex vertex) => (vertex.X * yawSin + vertex.Y * yawCos) * frame.Range;
        Vector Offset(Vertex vertex) => new((vertex.X * yawCos - vertex.Y * yawSin) * frame.Range,
            -Ahead(vertex) * pitchSin - vertex.Elevation * pitchCos);


        // Docking range is measured between ports, not from the center of the ship.
        // A bow or stern connector can put the target outside the nominal camera.
        var extent = frame.ShipBounds.Concat(new[] { frame.ShipConnector, frame.TargetConnector }.OfType<Vertex>())
            .Select(Offset).ToArray();
        double halfWidth = Math.Max(1, extent.Select(point => Math.Abs(point.X)).DefaultIfEmpty().Max());
        double halfHeight = Math.Max(1, extent.Select(point => Math.Abs(point.Y)).DefaultIfEmpty().Max());
        double nominalRadius = frame.Range;
        // Fit the complete ship at 1×. A deliberate zoom may crop the hull.
        double scale = dockingZoom * Math.Min(Math.Min(width, height) / (2 * nominalRadius),
            Math.Min(width / (2.2 * halfWidth), height / (2.2 * halfHeight)));
        var origin = new WpfPoint(ActualWidth / 2, 30 + height / 2);
        // Keep the gap between the ports centered when zooming past the fit.
        if (dockingZoom > 1 && frame.ShipConnector is { } own && frame.TargetConnector is { } other)
            origin -= (Offset(own) + Offset(other)) * (.5 * scale * (1 - 1 / dockingZoom));
        return new(origin,scale,dockingYaw,dockingPitch);
    }

    private OrbitProjection SpaceProjection(Snapshot space,TopoOrbit camera) =>
        new(MapCenter,camera.Zoom*Math.Max(1,Math.Min(ActualWidth-24,ActualHeight-55))/
            (2.05*Math.Min(altitudeLimit,space.Range)),camera.Yaw,Math.Clamp(SpaceTilt+camera.Tilt,-Math.PI/2,Math.PI/2));

    private readonly record struct PlanetProjection(double Center,double Relief,double Sin,double Cos,
        double Bank,double Height,double Tilt,double Depth,double Lift,Vector Pan);

    private PlanetProjection PlanetView(Snapshot data, TopoOrbit camera)
    {
        var known = data.Heights.OfType<double>().Where(double.IsFinite).ToArray();
        double minimum = known.Length > 0 ? known.Min() : 0;
        double maximum = known.Length > 0 ? known.Max() : 0;
        double center = (maximum + minimum) / 2;
        double relief = Math.Max(140, maximum - minimum);
        double headingSin = Math.Sin(pose.Heading+camera.Yaw), headingCos = Math.Cos(pose.Heading+camera.Yaw);
        double bank = Math.Clamp(pose.Roll, -.8, .8) * .14;
        double shipElevation = data.GroundElevation + pose.Altitude;
        double tilt = Math.Clamp(PlanetTilt+camera.Tilt, .34, Math.PI/2);
        double depth = Math.Clamp(Math.Sin(tilt) + Math.Clamp(pose.Pitch,-.8,.8)*.09, .30, 1);
        double lift = ActualHeight * .46 * Math.Cos(tilt) / Math.Max(relief, Math.Abs(shipElevation - center));
        var pan = camera.Pan.Offset(RenderSize,camera.Zoom);
        return new(center,relief,headingSin,headingCos,bank,shipElevation,tilt,depth,lift,pan);
    }

    private WpfPoint PlanetPosition(Vertex point,double scale,PlanetProjection view)
    {
        var (center,_,headingSin,headingCos,bank,_,_,depth,lift,pan)=view;
        double dx = point.X - pose.X, dy = point.Y - pose.Y;
        double across = dx * headingCos - dy * headingSin;
        double ahead = dx * headingSin + dy * headingCos;
        double screenX = across * scale;
        double screenY = -ahead * scale * depth - (point.Elevation - center) * lift;
        return new(ActualWidth / 2 + screenX - screenY * bank + pan.X, ActualHeight * .47 + screenY + screenX * bank + pan.Y);
    }

    private TopoOrbit KeepFocus(TopoOrbit next)
    {
        var focus=mapFocus??MapCenter;
        if (latest is { Altitude:null, Range:>0 } space)
        {
            orbitPivot ??= PickFocus(focus,SpaceProjection(space,orbit),orbit.Pan.Offset(RenderSize,orbit.Zoom),null,space);
            return next with { Pan=SpaceProjection(space,next).CenterOn(orbitPivot.Value,focus,RenderSize,next.Zoom) };
        }
        if (snapshot is not { Size:>1 } terrain || ActualWidth<=0 || ActualHeight<=0) return next;
        double Fit(PlanetProjection view) => ReliefSurface.Fit(terrain,RenderSize,view.Center,
            (point,scale)=>PlanetPosition(point,scale,view),next.Zoom,view.Pan);
        if (orbitPivot==null)
        {
            var before=PlanetView(terrain,orbit);
            var v=(focus-MapCenter-before.Pan)/(1+before.Bank*before.Bank);
            double elevation=reliefSurface.Elevation(focus,RenderSize)??before.Center;
            double fit=Fit(before);
            double across=(v.X+v.Y*before.Bank)/fit;
            double ahead=-(v.Y-v.X*before.Bank+(elevation-before.Center)*before.Lift)/(fit*before.Depth);
            orbitPivot=new(pose.X+across*before.Cos+ahead*before.Sin,
                pose.Y+ahead*before.Cos-across*before.Sin,elevation);
        }
        var after=PlanetView(terrain,next);
        var p=orbitPivot.Value;
        var projected=PlanetPosition(new(p.X,p.Y,p.Z),Fit(after),after);
        return next with { Pan=next.Pan.Move(focus-projected,RenderSize,next.Zoom) };
    }

    private static OrbitPoint Local(Vertex v,double range) => new(v.X*range,v.Y*range,v.Elevation);
    private static double CameraDepth(Vertex v,double range,OrbitProjection view) =>
        (v.X*Math.Sin(view.Yaw)+v.Y*Math.Cos(view.Yaw))*range*Math.Cos(view.Pitch)-v.Elevation*Math.Sin(view.Pitch);

    // Sample the visible surface once per gesture, including the front of
    // stacked blocks. Empty space uses the plane through the camera origin.
    private OrbitPoint PickFocus(WpfPoint focus, OrbitProjection view, Vector offset,DockingSnapshot? dock,Snapshot? map)
    {
        double range=dock?.Range??map!.Range;
        double depth=double.PositiveInfinity;
        if (renderedRocks!=null && rockRaster.DepthAt(focus.X/ActualWidth,focus.Y/ActualHeight) is { } z)
            depth=z+(dock?.RockOrigin is { } seat ? CameraDepth(seat,range,view) : 0);
        void Face(Vertex a,Vertex b,Vertex c)
        {
            WpfPoint Project(Vertex v)=>view.Project(Local(v,range))+offset;
            var p=Project(a);
            var ab=Project(b)-p;
            var ac=Project(c)-p;
            var q=focus-p;
            double det=Vector.CrossProduct(ab,ac);
            if (Math.Abs(det)<1e-8) return;
            double u=Vector.CrossProduct(q,ac)/det,v=Vector.CrossProduct(ab,q)/det;
            if (u<0 || v<0 || u+v>1) return;
            double d=CameraDepth(a,range,view)*(1-u-v)+u*CameraDepth(b,range,view)+v*CameraDepth(c,range,view);
            depth=Math.Min(depth,d);
        }
        void Part(Vertex[] part)
        {
            if (part.Length==3) Face(part[0],part[1],part[2]);
            if (part.Length!=8) return;
            foreach (var f in BoxFaces)
            {
                Face(part[f[0]],part[f[1]],part[f[2]]);
                Face(part[f[0]],part[f[2]],part[f[3]]);
            }
        }
        foreach (var grid in dock?.Grids??map?.StaticGrids??[])
        {
            var parts=dock!=null && grid.DockingParts is {Length:>0} ? grid.DockingParts : grid.Parts;
            if (parts is {Length:>0}) foreach (var p in parts) Part(p);
            else Part(grid.Corners);
        }
        if (dock!=null && shipTransparency<100)
            foreach (var p in dock.ShipParts) Part(p);
        foreach (var p in dock?.Voxels??map?.SpaceVoxels??[]) Part(p);
        return view.Pick(focus,offset,double.IsFinite(depth) ? depth : 0);
    }
}
