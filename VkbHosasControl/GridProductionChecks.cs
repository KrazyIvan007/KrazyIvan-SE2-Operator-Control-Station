using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Ocs.Production;
using ProductionReport = Ocs.Production.Monitor;

namespace VkbHosasControl;
internal sealed partial class GridControlPanelWindow
{
    internal static void CheckProduction(Action<Window,string> render)
    {
        static void Require(bool result,string label)
        {
            if (!result) throw new InvalidDataException("Production check: " + label);
        }
        var target = new Target(800,1000,2);
        Require(QuotaPlanner.Shortage(target,650,100,500,false)==250,"subtract queue without double counting containers");
        Require(QuotaPlanner.Shortage(target,650,150,500,false)==0,"minimum boundary");
        Require(QuotaPlanner.Shortage(target,800,100,500,true)==100,"refill across multiple orders");
        Require(QuotaPlanner.Shortage(target,800,100,1200,false)==300,"cargo exceeds grid quota");
        Require(QuotaPlanner.Shortage(null,30,20,75,false)==25,"container only");
        Require(QuotaPlanner.Shortage(null,30,20,0,false)==0,"sorting off");
        Require(QuotaPlanner.Batches(11,3)==4 && QuotaPlanner.Batches(1000,1)==50,"recipe output and batch cap");
        var root=Directory.CreateTempSubdirectory("OCS-Production-");
        string file = Path.Combine(root.FullName,"grid.production-command.json");
        var w=new GridControlPanelWindow(Path.Combine(root.FullName,"grid.control-panel-command.json"),new(),()=>{})
        {
            ShowActivated=false, ShowInTaskbar=false, Left=-3400, Top=10, WindowStartupLocation=WindowStartupLocation.Manual,
            Width=1360,Height=890
        };
        try
        {
            w.Show();
            w.RestoreView(new GridManagementView { Tab=9 });
            Require(w.gridPagesById[9].IsSelected,"restore page");
            string plate=Guid.NewGuid().ToString("N"), motor=Guid.NewGuid().ToString("N");
            var plan=new Plan(new() { [plate]=target },["1,2,3/assembler"],["bin1","bin2"]);
            var report=new ProductionReport(plan,false,[new("1,2,3/assembler","Assembler A","Idle"),new("4,5,6/assembler","Assembler B","Busy","Assembler","Current  20 × Pressure Pipe"),
                new("6,1,1/smelter","Smelter A","Idle","Smelter"),new("8,2,4/fab","Fabricator A","Idle","Fabricator"),
                new("8,1,4/gear","Gearforge A","Idle","Gearforge")],
                [new(motor,30,20,75,25,true),new(plate,650,100,500,250,true)],"Ready",Guid.Empty);
            Require(QuotaPlanner.Orders(report.Rows,plan).First().Id==plate,"priority");
            var world=Guid.NewGuid();
            var view=new CargoView(world,Environment.ProcessId,$"{world:N}/1",
                [new(1,"A-0 Scout 01",true,[new("bin1","Port cargo",true,[],[plate],Quotas:new(){{plate,250}}),
                    new("bin2","Starboard cargo",true,[],[plate,motor],Quotas:new(){{plate,250},{motor,75}})])],
                [new(plate,"Motherboard","Parts"),new(motor,"Pressure Pipe","Parts")],null,null,new(){{1,report}});
            var bins=view.Grids[0].Containers.Select(c => (c.Id,c.Quotas)).Append(("unselected",new() { [plate]=900 }));
            var demand=QuotaPlanner.CargoDemand(true,plan,bins);
            Require(demand[plate]==500 && demand[motor]==75 && QuotaPlanner.CargoDemand(false,plan,bins).Count==0,
                "combined assigned cargo, excluded container and paused sorting");
            var free = new DisplayChoice("4,2,1/def/1","Workshop · Right (2)","blockA",null);
            var used = new DisplayChoice("4,2,1/def/0","Workshop · Left (1)","blockA","Radar");
            var screens = new DisplayFeed("seat-session",[used,free],null,null);
            string lcdFile = Path.Combine(root.FullName,"grid.cockpit-command.json");
            void Feed() => w.RefreshCargoManager(JsonSerializer.SerializeToElement(new {GridId=view.Context,CargoManager=view,CockpitStreams=screens}));
            Feed();
            w.RestoreView(new GridManagementView { Tab=1 });
            Require(w.gridPagesById[1].IsSelected && w.cargoEnabled.Text.Contains("Checking containers"),"older cargo feed");
            var selectedBin = w.cargoContainer.SelectedItem;
            view = view with { Sorting = new() { [1]="No usable destination found. Check conveyor paths, filters and stocking targets." } };
            Feed();
            Require(selectedBin is CargoContainer { Id: "bin1" } && w.cargoEnabled.Text.Contains(view.Sorting[1]) && ReferenceEquals(selectedBin,w.cargoContainer.SelectedItem),
                "live sorting status preserves the current selection");
            render(w,"cargo-status");
            w.RestoreView(new GridManagementView { Tab=9 });
            var quotaGroup=w.displayGroups.Single(g=>g.Page==ProductionDisplay.Page);
            OutputRow First()=>quotaGroup.Rows[0];
            First().Screen.SelectedIndex=0;
            Require(!First().Stream.IsEnabled,"protect occupied LCD");
            First().Screen.SelectedIndex=1;
            Require(First().Stream.IsEnabled,"writable surface selected");
            First().Stream.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var start=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(lcdFile));
            Require(start.GetProperty("Screen").GetString()==free.Id && start.GetProperty("Block").GetString()==free.Block &&
                start.GetProperty("ProductionGrid").GetInt32()==1 && start.GetProperty("Page").GetString()==ProductionDisplay.Page &&
                start.GetProperty("Context").GetString()==screens.Context,"targeted LCD start");
            File.Delete(lcdFile);
            screens=screens with { Screens=[used,free with {Page=ProductionDisplay.Page}],
                CommandId=start.GetProperty("CommandId").GetString(),Message="Streaming saved quotas to Workshop · Right (2)." };
            Feed();
            Require(w.lcdRequest==null && First().Stream.IsEnabled && Equals(First().Stream.Content,"Stop Stream"),"confirmed LCD");
            var sections=ProductionDisplay.Sections(report,key => key==plate?"Motherboard":"Pressure Pipe",true);
            var page=ProductionDisplay.QuotaPage(sections,68,8,0);
            var second=ProductionDisplay.QuotaPage(sections,68,8,7);
            Require(page[0].Contains("1/2") && page[1].Contains("Paused") && page[3]==ProductionDisplay.Priorities &&
                page[4]==ProductionDisplay.Legend && page[7].StartsWith("Motherboard") &&
                page[7].Contains("650") && page[7].Contains("1000") && page[7].Contains("250") &&
                second[7].StartsWith("Pressure Pipe") && second[5]==page[5],"quota table and repeated legend");
            var layout=ProductionDisplay.QuotaLayout(page,12);
            Require(layout.Valid() && Ocs.Lcd.LcdLayout.NativeText(layout.Render(new Dictionary<string,Ocs.Lcd.LcdReading>(),68)).Contains("Paused"),"native LCD output");
            w.UpdateLayout();
            Require(w.productionPanel.IsVisible && w.containerChecks.Count==2 && w.machineChecks.Count==5,"telemetry");
            Require(QuotaPlanner.Kinds.Count==5 && QuotaPlanner.MachineKind(Guid.Empty)==null,"machine whitelist");
            var ingredients=ProductionAccess.Ingredients(["plate"],[("plate",["bar"]),("bar",["ore"]),("ore",["bar"]),("locked",["rare"])]);
            Require(ingredients.SetEquals(["plate","bar","ore"]),"only intermediate ingredients of unlocked blocks");
            var restricted=report with {Settings=Plan.Empty,Machines=[report.Machines[0] with {Unlocked=false,Recipes=[]}],Rows=[report.Rows[1] with {Craftable=false}]};
            Require(!ProductionAccess.Accepts(plan,restricted) && !ProductionAccess.Accepts(plan with {Assemblers=[]},restricted),"locked machine and quota refused");
            Require(ProductionAccess.Accepts(plan,restricted with {Settings=plan}) && ProductionAccess.Accepts(plan,report),"preserve saved locked quotas and allow accessible ones");
            var oldPlan=JsonSerializer.Serialize(new { plan.Items,plan.Assemblers,plan.Containers });
            Require(JsonSerializer.Deserialize<Plan>(oldPlan) is { CanResume:false },"legacy quotas stay paused");
            foreach(bool enabled in new[]{true,false})
                Require(JsonSerializer.Deserialize<Plan>(JsonSerializer.Serialize(plan with {Enabled=enabled}))!.CanResume==enabled,"resume and pause");
            void Press(string kind) => w.machineTypes[kind].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Press("Fabricator"); w.SelectMachines(true);
            Press("Assembler"); w.SelectMachines(true); w.SelectMachines(false);
            Require(w.machineChecks.Count(p=>p.Value.IsChecked==true)==1 && w.machineChecks["8,2,4/fab"].IsChecked==true,"bulk selection scope");
            Press("Refinery");
            Require(w.noMachines.Text=="No Refineries on this Grid" && w.noMachines.Foreground==System.Windows.Media.Brushes.Yellow &&
                !w.checkMachines.IsEnabled,"empty yellow label");
            render(w,"empty");
            Press("Fabricator"); w.SelectMachines(false);
            Press("Assembler"); w.machineChecks["1,2,3/assembler"].IsChecked=true;
            Require(w.machineLines["4,5,6/assembler"].Work.Text.Contains("Pressure Pipe"),"show queued work");
            w.machineChoices.SelectAll();
            Require(w.machineChoices.Keys.Count==2 && w.machineChecks.Values.Count(c=>c.IsChecked==true)==1,"selection independent of checks");
            w.machineItem.SelectedValue=plate;
            w.machineMin.Text="100"; w.machineGoal.Text="200"; w.EditMachineItem(false);
            Require(w.assignments.Count==2,"assigned to both");
            w.assignments["4,5,6/assembler"][plate]=new(120,210,2);
            w.ReadMachineItem();
            Require(w.machineMin.Text=="Mixed" && w.machineGoal.Text=="Mixed","mixed machine settings");
            w.machineGoal.Text="230"; w.EditMachineItem(false);
            Require(w.assignments.Values.All(items=>items[plate].Goal==230) &&
                w.assignments["4,5,6/assembler"][plate].Minimum==120 && w.assignments["1,2,3/assembler"][plate].Minimum==100,"mixed update preserves untouched fields");
            var extra=free with {Id="5,2,1/def/1",Block="blockB",Name="Factory floor"};
            screens=screens with {Screens=[..screens.Screens,extra]};
            Feed();
            quotaGroup.Add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var additional=quotaGroup.Rows[1];
            additional.Screen.SelectedIndex=1;
            Require(!additional.Stream.IsEnabled,"reject duplicate quota screen");
            additional.Screen.SelectedIndex=2;
            additional.Stream.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var added=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(lcdFile));
            Require(added.GetProperty("Screen").GetString()==extra.Id && added.GetProperty("Page").GetString()==ProductionDisplay.Page,"second quota display");
            File.Delete(lcdFile);
            screens=screens with { Screens=[used,free with {Page=ProductionDisplay.Page},extra with {Page=ProductionDisplay.Page}],
                CommandId=added.GetProperty("CommandId").GetString(),Message="Streaming quotas to two LCDs." };
            Feed();
            Require(quotaGroup.Rows.Count==2 && quotaGroup.Rows.All(r=>Equals(r.Stream.Content,"Stop Stream")),"both quota screens active");
            render(w,"production");
            First().Stream.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var stop=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(lcdFile));
            Require(stop.GetProperty("Page").ValueKind==JsonValueKind.Null && stop.GetProperty("Screen").GetString()==free.Id &&
                !File.Exists(file),"stop only the selected stream");
            File.Delete(lcdFile);
            screens=screens with {Context="new-seat",Screens=[used,free]};
            Feed();
            Require(First().Screen.SelectedIndex==-1 && !First().Stream.IsEnabled,"seat change clears LCD selection");
            view=view with {Context=$"{world:N}/2"};
            Feed();
            Require(!First().Screen.IsEnabled,"wrong grid");
            view=view with {Context=$"{world:N}/1"};
            Feed();
            var powerGroup=w.displayGroups.Single(g=>g.Page==ProductionDisplay.Power);
            var gasGroup=w.displayGroups.Single(g=>g.Page==ProductionDisplay.Gas);
            Require(powerGroup.Rows.Count==1 && gasGroup.Rows.Count==1,"one LCD row by default");
            powerGroup.Add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(powerGroup.Rows.Count==2 && gasGroup.Rows.Count==1,"independent LCD rows");
            powerGroup.Rows[0].Screen.SelectedIndex=1;
            powerGroup.Rows[0].Stream.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var sent=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(lcdFile));
            Require(sent.GetProperty("Page").GetString()==ProductionDisplay.Power,"power stream assignment");
            File.Delete(lcdFile);
            screens=screens with {Screens=[used with {Page=ProductionDisplay.Power},free with {Page=ProductionDisplay.Power}],
                CommandId=sent.GetProperty("CommandId").GetString()};
            Feed();
            Require(powerGroup.Rows.All(r=>Equals(r.Stream.Content,"Stop Stream")),"two active power screens");
            gasGroup.Rows[0].Screen.SelectedIndex=0;
            Require(!gasGroup.Rows[0].Stream.IsEnabled,"reject occupied display");
            w.productionRows[plate].Minimum.Text="1100";
            w.SendProduction(true);
            Require(!File.Exists(file),"invalid minimum");
            w.productionRows[plate].Minimum.Text="700";
            Feed();
            w.SendProduction(true);
            Request Read() => JsonSerializer.Deserialize<Request>(File.ReadAllText(file))!;
            var request=Read();
            Require(request.Settings!.Items[plate].Minimum==700 && request.Run && request.Settings.Assemblers.Length==1 &&
                request.Settings.Containers.Length==2 && request.World==view.World && request.Grid==1,"save and start");
            view.Production![1]=report with { CommandId=request.CommandId,Running=true, Settings=request.Settings };
            Feed();
            Require(w.waitingOrder==null && w.pauseOrders.IsEnabled,"acknowledgement");
            w.SendProduction(false,true);
            Require(Read() is { Run:false,Settings:null },"non-destructive pause");
            w.RefreshCargoManager(null);
            Require(!w.productionPanel.IsVisible,"disconnect");
            w.RestoreView(new GridManagementView {Tab=10});
            w.live=true;
            w.report=new Report("world/1","world/1/seat",[
                new("gasA","Port generator","O2H2Generator",null,true,X:4,Y:2,Z:1),
                new("gasB","Starboard generator","O2H2Generator",null,false,X:-4,Y:2,Z:1),
                new("o","Life support tank","Tank",null,true,"Auto"),new("h","Main fuel tank","Tank",null,true,"Auto")],
                [],null,null,Gas:[new("gasA","Generator",1,true),new("gasB","Generator",1,false),
                    new("o","O2",1,true,820,1000,"L"),new("h","H2",1,true,400,1000,"L")]);
            w.RefreshGas();
            Require(w.gasRows.Items.Count==2 && w.gasSummary.Text.Contains("82"),"O2 tanks");
            w.gasRows.SelectAll();
            Require(w.gasSelection.Text.Contains("Mixed"),"mixed power");
            w.gasRows.SelectedItems.Remove(w.gasRows.Items[1]);
            Require(w.gasSummary.Text.Contains("40") && w.gasRows.Keys.SetEquals(["gasA"]),"shared generators");
            render(w,"gas");
            w.SetGeneratorPower(false);
            var power=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(w.commandPath));
            Require(power.GetProperty("Action").GetString()=="SetEnabled" && power.GetProperty("ItemIds").GetArrayLength()==1 &&
                power.GetProperty("ItemIds")[0].GetString()=="gasA" && power.GetProperty("Value").GetString()=="False","only selected generator");
            w.report=w.report with { Gas=[] };
            w.RefreshGas();
            Require(w.gasMissing.Foreground==System.Windows.Media.Brushes.Yellow && !w.gasOn.IsEnabled,"empty gas view");

            File.Delete(w.commandPath);
            w.pending=null;
            w.RestoreView(new GridManagementView {Tab=2});
            var storage = new PowerManagementPane.Reading(750,1000,10,0,"kWh","kW");
            var snapshot = new PowerManagementPane.Snapshot(1000,storage,storage,storage,
                new(1200,0,1190,1190,1700,510,"kW"),[],
                [new("bat1","Batteries","Port battery",1,0,10,250,350,500),
                 new("bat2","Batteries","Starboard battery",1,0,0,250,400,500),
                 new("solar","Solar Panels","Solar array",1,300,0,400),
                 new("reactor","Reactors","Reactor A",1,840,0,1000),
                 new("wind","Wind Turbines","Turbine",1,60,0,100)]);
            w.powerPane.Refresh(JsonSerializer.SerializeToElement(new {GridId="world/1",WorldId="world",Ship="A-0 Scout 01",Power=snapshot}));
            w.report=new Report("world/1","world/1/seat",[
                new("bat1","Port battery","Battery",null,true,"Auto"),
                new("bat2","Starboard battery","Battery",null,true,"Charge"),
                new("solar","Solar array","Solar",null,true)],[],null,null);
            w.RefreshPowerBlocks();
            Require(w.sourceBars["Solar Panels"].Bar.Value==25 && w.sourceBars["Reactors"].Bar.Value==70,"generation shares");
            w.SelectPower(true);
            Require(w.sourceSelection.Text.Contains("Mixed"),"mixed modes");
            w.sourceRows.SelectedIndex=0;
            w.sourceRows.SelectedItems.Remove(w.sourceRows.Items[1]);
            Require(w.batteryActions.IsEnabled && w.powerOn.IsEnabled,"battery controls");
            w.SelectPower(true);
            w.ChangePower("SetMode","Discharge");
            Require(JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(w.commandPath)).GetProperty("ItemIds").GetArrayLength()==2,"change both mixed batteries");
            File.Delete(w.commandPath); w.pending=null; w.RefreshPowerBlocks();
            Feed();
            render(w,"power");
            w.sourceRows.SelectedItems.Remove(w.sourceRows.Items[1]);
            foreach (var mode in new[]{"Charge","Auto","Discharge"})
            {
                w.ChangePower("SetMode",mode);
                var change=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(w.commandPath));
                Require(change.GetProperty("Value").GetString()==mode && change.GetProperty("Action").GetString()=="SetMode" &&
                    change.GetProperty("ItemIds").GetArrayLength()==1 && change.GetProperty("ItemIds")[0].GetString()=="bat1","battery "+mode);
                File.Delete(w.commandPath); w.pending=null; w.RefreshPowerBlocks();
            }
            w.powerTypes["Engines"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(w.noSources.Text=="No Engines on this Grid" && !w.powerOff.IsEnabled,"no engines");
            w.powerTypes["Solar Panels"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            w.SelectPower(true);
            Require(w.batteryActions.Visibility==Visibility.Collapsed && w.PowerSelection().Single().Id=="solar","only visible power category");
            w.ChangePower("SetEnabled","False");
            Require(JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(w.commandPath)).GetProperty("ItemIds")[0].GetString()=="solar","switch selected solar");

            // Render an illustrative LCD using the same production rows and page sizing as the game.
            var demoMachines=Enumerable.Range(1,10).Select(i=>new Machine("fab"+i,"Fabricator "+i,"Busy","Fabricator")).ToArray();
            var demo=new ProductionReport(new Plan(new() { [plate]=new(30,50,2),[motor]=new(55555,99999,1) },
                demoMachines.Select(m=>m.Id).ToArray(),["bin1"],true),true,demoMachines,
                [new(plate,18,7,20,25,true),new(motor,12345,11111,55555,76543,true)],"Filling shortages",Guid.Empty);
            var pages=ProductionDisplay.Sections(demo,key => key==plate ? "Mainframe" : "Pressure Pipe",true);
            var sample=ProductionDisplay.QuotaPage(pages,68,15,0);
            static int[] Dividers(string line)=>Enumerable.Range(0,line.Length).Where(i=>line[i] is '│' or '┤' or '┼').ToArray();
            Require(sample[7].StartsWith("Mainframe ─") && sample[7].Contains("─┤ H") && sample[8].Contains("55555") && Dividers(sample[5]).Length==7 &&
                sample.Skip(6).All(row=>Dividers(row).SequenceEqual(Dividers(sample[5]))) &&
                sample[8].IndexOf("55555",StringComparison.Ordinal)+2==sample[5].IndexOf('M'),"five digit column alignment");
            var stress=ProductionDisplay.QuotaPage([["Running","10"],["Test","L","55555","55555","55555","55555","55555","55555"]],64,8,0);
            Require(stress[6].Length==64 && stress[6].All(c=>c is '─' or '┼') && stress[7].Split("55555").Length==7 && stress.All(l=>l.Length<=64),"six five-digit quantities");
            var nativeTable=ProductionDisplay.QuotaLayout(stress,10);
            var nativeRows=nativeTable.Render(new Dictionary<string,Ocs.Lcd.LcdReading>(),64);
            var output=Ocs.Lcd.LcdLayout.NativeText(nativeRows,64).Split("\n\n");
            int Indent(string text)=>text.TakeWhile(c=>c=='\u00a0').Count();
            Require(Indent(output[3])==Indent(output[4]) && Indent(output[3])==(64-ProductionDisplay.Legend.Length)/2,"aligned legend");
            Require(nativeTable.Valid() && Dividers(output[5]).SequenceEqual(Dividers(output[7])) &&
                output[7].Split("55555").Length==7,"native table preserves divider positions");
            var paused=ProductionDisplay.QuotaPage([["Paused","0"]],66,12,0);
            var noQuotas=ProductionDisplay.QuotaLayout(paused,12);
            var raw=Ocs.Lcd.LcdLayout.NativeText(noQuotas.Render(new Dictionary<string,Ocs.Lcd.LcdReading>(),66),66);
            Require(!raw.Contains((char)96) && output.All(line=>!line.Contains((char)96)) && raw.Contains("No active quotas") &&
                output[5].Contains(' ') && output[5].TrimEnd().EndsWith("N"),"plain LCD table, no code backgrounds or wrapped header");
            var example=pages.Concat(new string[][] {
                ["Steel Plate","M","8450","250","9000","10000","4500","1300"],
                ["Motor","M","128","12","150","200","80","60"],
                ["Cable","M","990","0","1000","1500","0","510"],
                ["Circuit Board","L","47","3","60","100","50","50"],
                ["Glass","L","300","0","250","500","125","0"],
                ["Rotor","L","60","0","50","80","15","0"]
            }).ToArray();
            sample=ProductionDisplay.QuotaPage(example,68,15,0);
            Require(sample.Skip(6).All(line=>Dividers(line).SequenceEqual(Dividers(sample[5]))),"long list aligned");
            var lcd=new StackPanel { Margin=new Thickness(12,5,12,12) };
            var preview=new Window { WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, ShowActivated=false,
                ShowInTaskbar=false, WindowStartupLocation=WindowStartupLocation.Manual, Left=-3300,Top=40,
                Width=920,Height=580,Content=lcd,Background=System.Windows.Media.Brushes.Black };
            var legend=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};
            foreach(var row in ProductionDisplay.QuotaLayout(sample,16).Lines)
            {
                bool title=row.Style=="Heading";
                bool center=row.Function=="Centered text";
                bool grouped=row.CenterGroupWidth>0;
                if(grouped && legend.Children.Count==0) lcd.Children.Add(legend);
                (grouped ? legend : lcd).Children.Add(new TextBlock { Text=row.Label, FontFamily=new System.Windows.Media.FontFamily(center?"Arial":"Consolas"),
                    FontSize=title?31:23,Margin=new Thickness(0,4,0,4),FontWeight=title?FontWeights.Bold:FontWeights.Normal,
                    TextAlignment=center && !grouped ? TextAlignment.Center : TextAlignment.Left,
                    Foreground=title ? System.Windows.Media.Brushes.Yellow : System.Windows.Media.Brushes.White });
            }
            preview.Show();
            try { render(preview,"quotas"); } finally {preview.Close();}
        }
        finally { w.Close(); root.Delete(true); }
    }
}
