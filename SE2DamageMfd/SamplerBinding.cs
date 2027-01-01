using System.IO;
using System.Text.Json;

namespace Ocs.Building;

internal sealed record SamplerBinding(int Key, int Modifiers, bool Enabled,bool Double=false)
{
    internal static readonly SamplerBinding Default = new(4, 4, true);

    // Modifier bits match WPF Alt, Control and Shift. Exclude placement/deletion and modifier-only clicks.
    internal bool Valid => Modifiers is >=0 and <=7 && Key is 4 or 5 or 6 or 8 or 9 or 13 or 32 or
        >=33 and <=40 or 45 or 46 or >=48 and <=57 or >=65 and <=90 or >=96 and <=135 or >=186 and <=192 or >=219 and <=222;
    internal bool Press(bool down,int modifiers,ref bool armed)
    {
        bool fire=armed && down && Enabled && modifiers==Modifiers;
        armed=!down;
        return fire;
    }
}

[Flags]
internal enum DepositKinds { None=0, Ores=1, Materials=2, Parts=4, FpsAmmo=8, ShipAmmo=16, Weapons=32, Tools=64, Bottles=128 }

internal sealed record ToolSettings(SamplerBinding Sample,SamplerBinding Deposit,SamplerBinding Pull,SamplerBinding Bulk,SamplerBinding Add,
    DepositKinds Categories,int Quantity,Guid Revision)
{
    internal const string FileName="building-tools.json";
    internal static readonly ToolSettings Defaults=new(SamplerBinding.Default,new(4,1,true),new(4,3,true),new(4,3,true,true),new(4,6,true),
        DepositKinds.Ores|DepositKinds.Materials|DepositKinds.Parts,1,Guid.Empty);
    internal static readonly string[] Names=["Block Sampler","Auto-Deposit","Build Planner","Bulk pull","Add to planner"];
    internal SamplerBinding this[int i]=>i switch {0=>Sample,1=>Deposit,2=>Pull,3=>Bulk,4=>Add,_=>throw new ArgumentOutOfRangeException()};
    internal ToolSettings Replace(int i,SamplerBinding b)=>i switch {0=>this with {Sample=b},1=>this with {Deposit=b},2=>this with {Pull=b},3=>this with {Bulk=b},4=>this with {Add=b},_=>throw new ArgumentOutOfRangeException()};
    internal bool Valid=>Sample is {Valid:true} && Deposit is {Valid:true} && Pull is {Valid:true} &&
        Add is {Valid:true} && !Clash(Add,Sample) && !Clash(Add,Deposit) && !Clash(Add,Pull) && !Clash(Add,Bulk) && Bulk is {Valid:true} && !Clash(Bulk,Pull) && !Clash(Bulk,Deposit) && !Clash(Bulk,Sample) && Quantity is >=1 and <=99 && (int)Categories is >=0 and <=255 &&
        !Clash(Sample,Deposit) && !Clash(Sample,Pull) && !Clash(Deposit,Pull);
    private static bool Clash(SamplerBinding a,SamplerBinding b)=>a.Enabled && b.Enabled && a.Key==b.Key && a.Modifiers==b.Modifiers && a.Double==b.Double;
    internal static ToolSettings Read(string path)
    {
        if(!File.Exists(path)) return Defaults;
        return JsonSerializer.Deserialize<ToolSettings>(File.ReadAllText(path)) is {Valid:true} s?s:
            throw new InvalidDataException("Invalid building shortcut settings.");
    }
}

internal sealed record PullLine(string Name,double Required,double Collected)
{
    internal double Remaining=>Math.Max(0,Required-Collected);
    internal PullLine Credit(double confirmed)=>this with {Collected=Math.Min(Required,Collected+Math.Max(0,confirmed))};
    internal double Request(double stock,double freeMass,double unitMass,bool divisible)
    {
        double amount=Math.Min(stock,Remaining);
        if(unitMass>0) amount=Math.Min(amount,Math.Max(0,freeMass)/unitMass);
        return double.IsFinite(amount) && amount>0 ? divisible ? amount : Math.Floor(amount) : 0;
    }
}
internal sealed record PullReport(int Process,Guid Revision,string Block,int Quantity,PullLine[] Lines,string Status)
{
    internal static string PathFor(int pid)=>Path.Combine(Path.GetTempPath(),"SE2OperatorControlStation",$"building-{pid}.json");
}

internal sealed class ToolPress
{
    private readonly bool[] armed=new bool[ToolSettings.Names.Length];
    private int pending=-1,alternate=-1;
    private long expires;
    internal void Reset(){Array.Clear(armed);pending=alternate=-1;}
    internal int Poll(ToolSettings settings,long now,Func<int,bool> down)
    {
        int result=-1;
        if(alternate>=0 && now>expires){result=pending;pending=alternate=-1;}
        int single=-1,twice=-1;
        for(int i=0;i<armed.Length;i++)
        {
            var b=settings[i];
            if(!down(b.Key)){armed[i]=true;continue;}
            if(!armed[i] || !b.Press(true,(down(18)?1:0)|(down(17)?2:0)|(down(16)?4:0),ref armed[i]) ||
                down(91) || down(92))continue;
            if(b.Double)twice=i;else single=i;
        }
        if(twice<0 && single<0) return result;
        if(twice>=0 && alternate==twice){pending=alternate=-1;return twice;}
        pending=alternate=-1;
        if(twice<0) return single;
        alternate=twice;pending=single;expires=now+320;
        return result;
    }
    internal bool Waiting=>alternate>=0;
}
