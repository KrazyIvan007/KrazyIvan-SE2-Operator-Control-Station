namespace Ocs.Lcd;

// One grid-local index per completed scan. Only a coincident port on a
// different block can complete a socket. Grid motion never enters the key.
internal sealed class RadarPortIndex
{
    private readonly Dictionary<(long X,long Y,long Z),int> owners=new();

    private static (long,long,long) Key(double x,double y,double z) =>
        ((long)Math.Round(x*100),(long)Math.Round(y*100),(long)Math.Round(z*100));

    internal void Add(double x,double y,double z,int block)
    {
        var key=Key(x,y,z);
        if(!owners.TryAdd(key,block) && owners[key]!=block) owners[key]=-1;
    }

    internal bool Touching(double x,double y,double z)=>owners.GetValueOrDefault(Key(x,y,z))==-1;
}
