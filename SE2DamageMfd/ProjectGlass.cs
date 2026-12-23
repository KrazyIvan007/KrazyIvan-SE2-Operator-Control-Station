namespace VkbHosasControl;

internal sealed partial class GridFloorPlan
{
    internal const string FlatPane="32dcc512-4923-4c57-b46d-e9de82eab7b8",
        ShortSlope="668d8a4a-965f-411f-b7bf-db69bdaa0c1f",
        LongSlope="d5174ce3-54cb-4249-bb39-67bfa79450fc";
    internal bool Glass=>Plan.Enclosed && Plan.Armor?.GlassRoof==true;
    internal readonly List<Piece> Panes=[];
    private readonly List<(int X,int Z,int From,int To)> trim=[];
    private int paneRun;

    // The higher edge of a slope and the lower edge of the next meet a common
    // half-metre beam. Both courses touch its sides rather than meeting diagonally.
    private int GlassRise(int depth)
    {
        paneRun=depth>=23?10:5;
        int tiers=Math.Min(3,(depth-1)/(2*(paneRun+1)));
        return tiers*4;
    }

    private void BuildGlassRoof()
    {
        if(RoofDeck.Count==0)return;
        if(X>512 || Z>512)
        {
            PlacementError="Glass roof requires a footprint within 256 m per axis.";
            Issues.Add(PlacementError);
            return;
        }
        int eave=Y-1-Rise;
        var covered=new bool[X,Z];
        foreach(var strip in RoofDeck)
            for(int z=strip.Z;z<strip.Z+strip.Depth;z++)
            for(int x=strip.Left;x<strip.Right;x++)covered[x,z]=true;
        bool Outside(int x,int z)=>z<0 || z>=Z || x<0 || x>=X || !covered[x,z];
        void Beam(int start,int depth,int level,bool slope=false,int turn=0)
        {
            // Fit whole panes into each continuous run with room for its frame.
            bool FitsPane(int x)
            {
                if(x>=X || depth<5)return false;
                for(int z=start-1;z<=start+depth;z++)
                    if(Outside(x-1,z)||Outside(x,z)||Outside(x+1,z))return false;
                return true;
            }
            var glazed=new bool[X];
            string id=slope?(depth==10?LongSlope:ShortSlope):FlatPane;
            for(int lo=0;lo<X;)
            {
                if(!FitsPane(lo)){lo++;continue;}
                int hi=lo+1;
                while(FitsPane(hi))hi++;
                int span=(hi-lo)/5*5,first=lo+(hi-lo-span)/2;
                Array.Fill(glazed,true,first,span);
                for(int x=first;x<first+span;x+=5)
                    Panes.Add(new(id,slope?"Sloped roof glass":"Flat roof glass",x,level,start,
                        5,slope?5:1,depth,slope?turn:5));
                lo=hi;
            }
            for(int z=start;z<start+depth;z++)
            for(int x=0;x<X;x++)
            {
                if(!covered[x,z] || glazed[x])continue;
                // Close gable ends and steps in the exterior outline down to the wall.
                bool edge=Outside(x-1,z) || Outside(x+1,z) || Outside(x,z-1) || Outside(x,z+1);
                int from=edge?eave:level, to=level+(slope?4:0);
                trim.Add((x,z,from,to));
                LightCount+=to-from+1;
            }
        }
        int side=0;
        for(int step=0;step<Rise;step+=4)
        {
            Beam(side,1,eave+step);
            Beam(Z-1-side,1,eave+step);
            Beam(side+1,paneRun,eave+step,true,0);
            Beam(Z-side-paneRun-1,paneRun,eave+step,true,2);
            side+=paneRun+1;
        }
        // Keep a continuous ridge cap and eaves. Fit flat windows between them.
        int middle=Z-2*side;
        int panels=Math.Max(0,(middle-2)/5), inset=(middle-panels*5)/2;
        for(int z=side;z<Z-side;)
        {
            int depth=z>=side+inset && z<side+inset+panels*5?5:1;
            Beam(z,depth,Y-1);
            z+=depth;
        }
        if(Panes.Count==0 || Rise>0 && !Panes.Any(p=>p.Id!=FlatPane))
        {
            if(Plan.RoofSections!=null)Issues.Add("The remaining roof uses armor framing where whole glass panels do not fit.");
            else Issues.Add(PlacementError="Widen the footprint to fit the selected glass roof.");
        }
    }

    private IEnumerable<Piece> GlassPieces()
    {
        foreach(var pane in Panes)yield return pane;
        foreach(var part in trim)
            for(int y=part.From;y<=part.To;y++)
                yield return new(Light,"Roof frame",part.X,y,part.Z);
    }
}
