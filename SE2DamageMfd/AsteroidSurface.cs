using Keen.VRage.Library.Mathematics;

namespace SE2DamageMfd;

// Surface nets. Each vertex is the mean of the density crossings of one
// cell. Only a sign-changing edge generates a quad between adjacent cells.
// No angular-neighbour joins, convex hulls, or connections between volumes.
internal sealed record AsteroidSurface(Vector3D[] Points, int[] Indices)
{
    // Collapse only existing edges inside a coarse cell. Distinct islands can
    // occupy the same cell without acquiring a bridge across empty space.
    internal AsteroidSurface Reduce(int step)
    {
        if (Points.Length<128) return this;
        int[] parent=Enumerable.Range(0,Points.Length).ToArray();
        int Root(int i)
        {
            while (parent[i]!=i) i=parent[i]=parent[parent[i]];
            return i;
        }
        var buckets=Points.Select(p=>((int)(p.X/step),(int)(p.Y/step),(int)(p.Z/step))).ToArray();
        for(int k=0;k<Indices.Length;k+=3)
        for(int j=0;j<3;j++)
        {
            int a=Indices[k+j], b=Indices[k+(j+1)%3];
            if (buckets[a]==buckets[b]) parent[Root(b)]=Root(a);
        }
        var sums=new Vector3D[Points.Length];
        int[] count=new int[Points.Length], remap=new int[Points.Length];
        Array.Fill(remap,-1);
        for(int i=0;i<Points.Length;i++)
        {
            int a=Root(i);
            sums[a]+=Points[i];
            count[a]++;
        }
        var vertices=new List<Vector3D>();
        var faces=new List<int>();
        int Add(int i)
        {
            if (remap[i]>=0) return remap[i];
            remap[i]=vertices.Count;
            vertices.Add(sums[i]/count[i]);
            return remap[i];
        }
        for(int k=0;k<Indices.Length;k+=3)
        {
            int a=Root(Indices[k]),b=Root(Indices[k+1]),c=Root(Indices[k+2]);
            if (a==b || b==c || a==c) continue;
            faces.Add(Add(a)); faces.Add(Add(b)); faces.Add(Add(c));
        }
        return faces.Count==0 ? this : new(vertices.ToArray(),faces.ToArray());
    }

    // Group face-adjacent solid samples of the same ore. Mark a sampled point
    // near each cluster's centre so a hollow deposit never points to empty space.
    internal static IEnumerable<(Vector3D Position,string Name,float OreFraction)> FindDeposits(
        byte[] density,byte[] materials,Vector3I size,string?[] names)
    {
        int row=size.X, slab=row*size.Y;
        var visited=new bool[density.Length];
        var cells=new List<int>();
        var found=new List<(Vector3D Point,string Name,int Count)>();
        Vector3D At(int i)=>new(i%row,(i%slab)/row,i/slab);
        for(int seed=0;seed<density.Length;seed++)
        {
            if (visited[seed] || density[seed]<128 || names[materials[seed]] is not string name ||
                string.IsNullOrWhiteSpace(name)) continue;
            cells.Clear();
            void Visit(int i)
            {
                if ((uint)i>=density.Length || visited[i] || density[i]<128 || names[materials[i]]!=name) return;
                visited[i]=true;
                cells.Add(i);
            }
            Visit(seed);
            var mean=Vector3D.Zero;
            for(int n=0;n<cells.Count;n++)
            {
                int i=cells[n];
                mean+=At(i);
                if(i%row>0) Visit(i-1);
                if(i%row<row-1) Visit(i+1);
                if(i%slab>=row) Visit(i-row);
                if(i%slab<slab-row) Visit(i+row);
                Visit(i-slab);
                Visit(i+slab);
            }
            mean/=cells.Count;
            int closest=cells.MinBy(i=>(At(i)-mean).LengthSquared());
            found.Add((At(closest),name,cells.Count));
        }
        // Approximate this material's share of solid samples within two cells.
        // Empty space near the crust must not dilute a surface deposit.
        float LocalShare(Vector3D point,string name)
        {
            int ore=0,solid=0;
            for(int dz=-2;dz<=2;dz++)
            for(int dy=-2;dy<=2;dy++)
            for(int dx=-2;dx<=2;dx++)
            {
                int weight=5-dx*dx-dy*dy-dz*dz;
                int x=(int)point.X+dx,y=(int)point.Y+dy,z=(int)point.Z+dz;
                if (weight<=0 || (uint)x>=size.X || (uint)y>=size.Y || (uint)z>=size.Z) continue;
                int i=x+y*row+z*slab;
                if (density[i]<128) continue;
                int mass=weight*density[i];
                solid+=mass;
                if (names[materials[i]]==name) ore+=mass;
            }
            return solid>0 ? (float)ore/solid : 0;
        }
        return found.OrderByDescending(d=>d.Count).Take(12)
            .Select(d=>(d.Point,d.Name,LocalShare(d.Point,d.Name)));
    }

    internal static AsteroidSurface Build(byte[] density, Vector3I size)
    {
        int row=size.X, slab=row*size.Y;
        int[] step=[1,row,slab];
        int[] corner=[0,1,row,1+row,slab,slab+1,slab+row,slab+row+1];
        var nodes=new int[density.Length];
        Array.Fill(nodes,-1);
        var points=new List<Vector3D>();
        var faces=new List<int>();
        for (int z=0;z<size.Z-1;z++)
        for (int y=0;y<size.Y-1;y++)
        for (int x=0;x<size.X-1;x++)
        {
            int i=x+row*y+slab*z;
            int mask=0;
            for (int j=0;j<8;j++) if (density[i+corner[j]]>=128) mask|=1<<j;
            if (mask is 0 or 255) continue;
            var sum=Vector3D.Zero;
            int n=0;
            for (int dim=0;dim<3;dim++)
            for (int a=0;a<8;a++)
            {
                int bit=1<<dim;
                if ((a&bit)!=0 || ((mask>>a ^ mask>>(a|bit))&1)==0) continue;
                int k=i+corner[a];
                double t=(127.5-density[k])/(density[k+step[dim]]-density[k]);
                sum+=new Vector3D((a&1)+(dim==0?t:0), ((a>>1)&1)+(dim==1?t:0), (a>>2)+(dim==2?t:0));
                n++;
            }
            nodes[i]=points.Count;
            points.Add(new Vector3D(x,y,z)+sum/n);
            for (int d=0;d<3;d++)
            {
                if (((mask ^ (mask>>(1<<d)))&1)==0 ||
                    d!=0 && x==0 || d!=1 && y==0 || d!=2 && z==0) continue;
                int u=step[(d+1)%3], v=step[(d+2)%3];
                int a=nodes[i],b=nodes[i-u],c=nodes[i-u-v],e=nodes[i-v];
                if (b<0 || c<0 || e<0) continue;
                if ((mask&1)==0) (b,e)=(e,b);
                faces.Add(a); faces.Add(b); faces.Add(c);
                faces.Add(a); faces.Add(c); faces.Add(e);
            }
        }
        return new(points.ToArray(),faces.ToArray());
    }
}
