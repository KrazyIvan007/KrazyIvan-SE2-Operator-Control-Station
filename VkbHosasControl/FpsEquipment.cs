using V3 = System.Numerics.Vector3;

namespace VkbHosasControl;

internal sealed partial class FpsRadarWindow
{
    // Schematic silhouettes only for equipment whose measured collider has no
    // usable detail. Coordinates run from 0 to 1 along the three mounting axes.
    private sealed record EquipmentMesh(V3[] Vertices,(int A,int B,int C,float Shade)[] Faces)
    {
        internal static readonly Dictionary<string,EquipmentMesh> Models=Build();
        private static Dictionary<string,EquipmentMesh> Build()
        {
            var models=new Dictionary<string,EquipmentMesh>();
            var points=new List<V3>();
            var faces=new List<(int,int,int,float)>();
            void Finish(string name)
            {
                models.Add(name,new(points.ToArray(),faces.ToArray()));
                faces.Clear();
                points.Clear();
            }

            // Extrude a convex profile. Axis 1 is vertical, 2 is along the nose.
            void Extrude((float X,float Z)[] ring,float low,float high,float shade,int axis=1)
            {
                int start=points.Count,n=ring.Length;
                for(int side=0;side<2;side++)
                    foreach(var (x,z) in ring)
                    {
                        float y=side==0?low:high;
                        points.Add(axis==1?new(x,y,z):axis==2?new(x,z,y):new(y,x,z));
                    }
                for(int i=0;i<n;i++)
                {
                    int a=start+i,b=start+(i+1)%n;
                    faces.Add((a,b,b+n,shade)); faces.Add((a,b+n,a+n,shade));
                    if (i>0 && i<n-1)
                    {
                        faces.Add((start,b,a,shade));
                        faces.Add((start+n,a+n,b+n,shade));
                    }
                }
            }
            void Box(float x,float y,float z,float w,float h,float d,float shade=1,float cut=0)
            {
                float r=x+w,b=z+d,c=cut;
                Extrude(c<=0 ? [(x,z),(r,z),(r,b),(x,b)] :
                    [(x+c,z),(r-c,z),(r,z+c),(r,b-c),(r-c,b),(x+c,b),(x,b-c),(x,z+c)],y,y+h,shade);
            }
            void Drum(float x,float z,float r,float from,float to,float shade=1,int axis=1)
            {
                var ring=Enumerable.Range(0,12).Select(i=>i*MathF.Tau/12)
                    .Select(a=>(x+r*MathF.Cos(a),z+r*MathF.Sin(a))).ToArray();
                Extrude(ring,from,to,shade,axis);
            }
            for(int axis=0;axis<3;axis++)
            {
                Drum(.5f,.5f,.5f,.06f,.94f,.75f,axis);
                Drum(.5f,.5f,.31f,0,1,1.4f,axis);
                Finish("Wheel"+axis);
            }
            void Base()=>Box(0,0,0,1,.12f,1,.78f,.075f);
            void Frame(float w)
            {
                foreach(float x in new[]{0,1-w}) foreach(float z in new[]{0,1-w})
                    Box(x,0,z,w,1,w,1.3f);
            }
            Base();
            Box(.06f,.12f,.09f,.88f,.72f,.82f,.66f,.1f);
            Box(.015f,.83f,.015f,.97f,.12f,.97f,1.2f,.09f);
            Frame(.095f);
            foreach(float z in new[]{.03f,.88f})
            {
                Box(.18f,.23f,z,.64f,.51f,.09f,.39f);
                for(int i=0;i<4;i++) Box(.23f,.28f+.108f*i,z-.015f,.54f,.041f,.12f,1.24f);
            }
            for(int i=0;i<4;i++) Box(.17f,.95f,.16f+.19f*i,.66f,.05f,.108f,.83f);
            Drum(.5f,.51f,.205f,0,1,1.13f,0);
            Drum(.5f,.51f,.14f,.0f,.03f,.45f,0);
            Finish("Assemblers");

            Base();
            Box(.06f,.11f,.12f,.88f,.36f,.78f,.77f,.08f);
            foreach(float x in new[]{.28f,.72f})
            {
                Drum(x,.44f,.201f,.38f,.94f,.96f);
                foreach(float y in new[]{.47f,.79f,.92f}) Drum(x,.44f,.22f,y,y+.045f,1.28f);
                Drum(x,.44f,.14f,.96f,1,.55f);
                Drum(x,.79f,.068f,.45f,.9f,1.32f);
                Drum(x,.26f,.123f,.025f,.15f,1.25f,2);
            }
            Box(.14f,.34f,.06f,.72f,.065f,.09f,1.25f);
            Finish("Refineries");

            Box(.05f,.025f,.18f,.9f,.92f,.64f,.58f);
            foreach(float x in new[]{0,.87f}) Box(x,0,0,.13f,1,1,1.22f);
            foreach(float x in new[]{.15f,.52f}) Box(x,.06f,.1f,.33f,.78f,.8f,.95f);
            Box(.13f,.87f,0,.74f,.13f,1,1.32f);
            Box(.12f,0,0,.76f,.045f,1,.89f);
            Finish("Doors");

            Base(); Frame(.105f);
            Box(.05f,.09f,.05f,.9f,.85f,.9f,.8f,.095f);
            Box(.01f,.89f,.01f,.98f,.11f,.98f,1.13f,.08f);
            foreach(float x in new[]{.14f,.79f}) Box(x,.1f,.015f,.07f,.89f,.97f,1.16f);
            Box(.29f,.29f,0,.42f,.42f,1,1.37f,.035f);
            Box(.35f,.35f,0,.3f,.3f,1,.4f);
            Box(.28f,.98f,.28f,.44f,.02f,.44f,.55f);
            Finish("Cargo");

            Base();
            Box(.03f,.12f,.14f,.94f,.78f,.72f,.47f);
            for(int i=0;i<5;i++) Box(.06f+i*.18f,.16f,.04f,.145f,.71f,.92f,1.07f,.03f);
            Box(0,.9f,0,1,.1f,1,1.2f,.06f);
            Finish("Batteries");

            Drum(.5f,.5f,.44f,.08f,.92f);
            foreach(float y in new[]{.12f,.78f}) Drum(.5f,.5f,.49f,y,y+.09f,1.25f);
            Drum(.5f,.5f,.34f,.03f,.97f,.74f);
            Drum(.5f,.5f,.14f,0,1,1.24f);
            Finish("Tanks");

            Base();
            Drum(.5f,.5f,.38f,.11f,.92f,.69f);
            for(int i=0;i<5;i++) Drum(.5f,.5f,.48f,.19f+i*.15f,.26f+i*.15f,1.09f);
            Drum(.5f,.5f,.29f,.91f,1,1.22f);
            Finish("Reactors");

            foreach(string kind in new[]{"Thrusters","Connectors"})
            {
                Box(.02f,.02f,.68f,.96f,.96f,.32f,.76f,.10f);
                Drum(.5f,.5f,.35f,.12f,.78f,.85f,2);
                Drum(.5f,.5f,.48f,.04f,.19f,1.2f,2);
                Drum(.5f,.5f,.35f,.01f,.08f,.38f,2);
                if (kind=="Connectors") Drum(.5f,.5f,.19f,0,.025f,1.4f,2);
                else for(int i=0;i<3;i++) Drum(.5f,.5f,.41f,.23f+i*.15f,.29f+i*.15f,1.13f,2);
                Finish(kind);
            }
            Base();
            Drum(.5f,.5f,.41f,.1f,.86f);
            Drum(.5f,.5f,.49f,.4f,.62f,1.28f);
            Drum(.5f,.5f,.27f,.8f,1,.59f);
            Finish("Gyros");

            Box(.25f,0,.28f,.5f,.32f,.5f,.7f);
            Box(.09f,.32f,.09f,.82f,.13f,.86f,1.15f,.08f);
            Box(.14f,.44f,.76f,.72f,.56f,.19f,.94f,.07f);
            foreach(float x in new[]{0,.86f}) Box(x,.4f,.16f,.14f,.19f,.74f,1.23f);
            Finish("Seats");
            return models;
        }
    }
}
