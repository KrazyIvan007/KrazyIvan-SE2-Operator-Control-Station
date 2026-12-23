using System.Text.Json;
using SE2Core;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Library.Definitions;
using VkbHosasControl;
namespace SE2DamageMfd.Game;
internal static class ProjectRecipes
{
    private static Guid last;
    internal static void ReadOnce(Guid world,string telemetry)
    {
        if(world==last)return;
        last=world;
        if(world==Guid.Empty)return;
        try
        {
            static Dictionary<string,decimal> Parts(IEnumerable<ItemAmount> list)
            {
                var result=new Dictionary<string,decimal>();
                foreach(var row in list)
                {
                    string id=row.Item.Guid.ToString();
                    result[id]=result.GetValueOrDefault(id)+(decimal)(double)row.Amount;
                }
                return result;
            }
            var costs=new ProjectCosts(Environment.ProcessId,world,new());
            foreach(var recipe in DefinitionManager.Instance.GetDefinitionsOfType<CubeBlockRecipeDefinition>())
            {
                if(recipe.CriticalItems==null || recipe.OptionalItems==null)continue;
                var critical=Parts(recipe.CriticalItems);
                if(critical.Count>0)costs.Items[recipe.Guid.ToString()]=new(critical,Parts(recipe.OptionalItems));
            }
            if(costs.Items.Count==0){last=Guid.Empty;return;}
            var path=Path.Combine(Path.GetDirectoryName(telemetry)!,"project-recipes.json");
            _=Task.Run(()=>
            {
                try
                {
                    var staging=path+"."+world.ToString("N")+".tmp";
                    File.WriteAllBytes(staging,JsonSerializer.SerializeToUtf8Bytes(costs));
                    File.Move(staging,path,true);
                }
                catch(Exception e){Log.Write("Project costs: "+e.Message);}
            });
        }
        catch(Exception e){Log.Write("Project recipe collection: "+e.Message);}
    }
}
