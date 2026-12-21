using System;
using System.IO;
using System.Linq;
using BetterFuelsApi;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using System.Reflection;

class Checks
{
    static int passed;
    static void Check(bool ok,string name)
    {
        if (!ok) throw new Exception("Failed: "+name);
        Console.WriteLine("PASS "+name); passed++;
    }
    static bool Near(double a,double b) => Math.Abs(a-b)<0.0002;
    static bool Invalid(Action action)
    {
        try { action();return false; }catch{return true;}
    }
    static Fuel Grade(string id,float mj=36,float eff=1) => new Fuel{Id=id,Name=id,Unit="L",Price=3,MJPerUnit=mj,Efficiency=eff,
        KgPerUnit=.9f,MaxBurnPerSecond=2,AirKgPerUnit=10,IgnitionC=250,SustainC=130};
    static void Main(string[] args)
    {
        var f=Grade("check.basic");f.Check();
        var t=new Tank(f,100,0);
        Check(!t.CanAccept(-1)&&!t.CanAccept(float.NaN)&&!t.CanAccept(100.1f),"invalid quantities");
        t.Deliver(100);
        Check(t.Free==0 && Near(t.EnergyMJ,3600) && Near(t.MassKg,90),"tank mass and energy");
        Check(Invalid(()=>t.Deliver(1)) && t.Amount==100,"no overfill");
        var b=new Burner();
        Check(!b.Step(t,1,249,100,1,1000).Burning && t.Amount==100,"cold start blocked");
        var x=b.Step(t,1,250,100,1,18000,.5f);
        Check(Near(x.Units,1)&&Near(x.PowerKW,18000)&&Near(x.ChemicalMJ,x.WasteMJ+x.UsefulMJ),"ignition and energy balance");
        Check(b.Step(t,1,130,100,1,6000).Burning,"hot sustained burn");
        Check(!b.Step(t,1,129,100,1,6000).Burning,"flameout");
        Check(Near(b.Step(t,1,280,2,2,100000).Units,.2),"air limited");
        Check(Near(b.Step(t,.25f,280,100,10,100000).Units,.5),"burn rate limited");
        Check(Near(b.Step(t,1,280,100,.1f,100000).Units,.1),"pump limited");
        Check(!b.Step(t,0,280,100,1,1000).Burning && !b.Step(t,1,280,100,1,float.NaN).Burning,"pause and invalid demand");
        var premium=new Tank(Grade("check.premium",42,.95f),100,100);
        var cheap=new Tank(Grade("check.cheap",32,.75f),100,100);
        var a=b.Step(cheap,1,300,100,1,5000);
        var p=b.Step(premium,1,300,100,1,5000);
        Check(p.Units<a.Units&&Near(p.PowerKW,a.PowerKW),"premium range at equal load");
        Check(b.Step(premium,1,300,100,1,60000).PowerKW>b.Step(cheap,1,300,100,1,60000).PowerKW,"premium peak output");
        var e=Grade("check.charge");e.Kind="electric";
        Check(!b.Step(new Tank(e,100,100),1,9999,100,1,60000).Burning,"charging cannot burn");
        e.Kind="inert";
        Check(!b.Step(new Tank(e,100,100),1,9999,100,1,60000).Burning,"inert cannot burn");
        var small=new Tank(f,1,.01f);
        Check(Near(b.Step(small,1,300,100,1,60000).PowerKW,360)&&small.Amount==0&&!b.Lit,"starvation");
        var huge=new Tank(f,50000,50000);
        for(int i=0;i<10000;i++)huge.Consume(.0001f);
        Check(huge.Amount==49999,"small draws on a large tank");
        var drainTank=new Tank(f,100,40);
        var target=new DrainTarget{Custom=drainTank,Label="X",Unit="L"};
        Check(Near(target.Remove(15),15) && Near(target.Amount,25) && target.Capacity==100,"radio drain removes physical units");
        Check(Near(target.Remove(60),25) && target.Amount==0 && target.Remove(1)==0 && target.Remove(float.NaN)==0,"radio drain stops at empty");
        Check(Invalid(()=>Api.EnableRadioDrain(0)) && Invalid(()=>Api.EnableRadioDrain(float.NaN)),"radio drain time validated");
        var r=new LicenseRule{All=new[]{"general:ManualService"},Any=new[]{"job:Hazmat1","custom:oil"}};
        Check(r.Missing(y=>y=="custom:oil")=="general:ManualService","mandatory license");
        Check(r.Missing(y=>y=="general:ManualService")!=null && r.Missing(y=>y!="job:Hazmat1")==null,"alternative licenses");
        Api.RegisterLicense("test",()=>true);
        Check(Api.HasLicense("custom:test")&&!Api.HasLicense("custom:missing"),"custom licenses fail closed");
        Check(Invalid(()=>Pack.Parse("{\"Fules\":[]}")),"typo rejected");
        Check(Invalid(()=>Pack.Parse("{\"Fuels\":[{\"Id\":\"dv.diesel\"}]}")),"stock IDs protected");
        Check(Invalid(()=>Rules.AssetPath(".","../outside")),"asset path");
        var diesel=Grade("check.diesel",42,1);
        var spec=new EngineSpec{ReferenceMJ=36,MaxPowerRatio=1.15f};
        Check(Near(Engines.EquivalentUnits(diesel,spec),42f/36),"diesel energy conversion");
        diesel.PowerRatio=1.2f;
        Check(Near(Engines.EquivalentUnits(diesel,spec),42/(36*1.15)),"diesel power cap with consumption cost");
        Check(Engines.EquivalentUnits(e,spec)==0,"inert engine input excluded");
        var instance=(TrainCar)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(TrainCar));
        var input=new JObject{[Api.SaveKey]=new JObject{["foreign.grade"]=123.5}};
        Api.Restore(instance,input);
        var output=new JObject{["carState"]=new JObject{["stock"]=500}};
        Api.Save(instance,output);
        Check((int)output["carState"]["stock"]==500 && Near((double)output["carState"][Api.SaveKey]["foreign.grade"],123.5),"per-car save retains native and unregistered data");
        Api.Forget(instance);var recycled=new JObject();Api.Save(instance,recycled);
        Check(!recycled.HasValues,"pooled car cleanup");
        Check(Api.GetStopStatus("unregistered")=="Unregistered","no implicit stations");
        var entry=(UnityModManagerNet.UnityModManager.ModEntry)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(UnityModManagerNet.UnityModManager.ModEntry));
        BetterFuelsApi.Main.Load(entry);
        Check(entry.OnGUI==null && entry.OnUpdate==null && Api.Models.Count==0,"no default UI, polling or equipment");
        Check(Invalid(()=>Api.RegisterDefinitions("{\"Stops\":[{\"Id\":\"x\",\"Fuel\":\"dv.oil\",\"Bundle\":\"x\",\"Prefab\":\"y\",\"Offset\":[1,2,3]}]}")),"bundle requires a caller asset directory");
        Api.RegisterFuel(Grade("check.collision"));
        Check(Invalid(()=>Api.RegisterFuel(Grade("check.collision"))),"duplicate registration blocked");
        Api.RegisterOilMode("test-loco",OilSupplyMode.Shared);
        Check(Api.GetOilMode("test-loco")==OilSupplyMode.Shared && Api.GetOilMode("unknown")==null,"per-livery oil supply mode");
        Check(Invalid(()=>Api.RegisterOilMode("test-loco",OilSupplyMode.Auto)),"conflicting oil mode rejected");
        var fluid=new Fuel{Id="check.hyd",Name="HYD",Kind="inert",Group="dv.oil",Circuit="test.hyd",Price=3,Unit="L",ServiceLife=1.25f};
        fluid.Check();
        var reservoir=new FluidReservoir("test.hyd",10);
        Check(reservoir.TryFill(fluid,5)&&Near(reservoir.Amount,5)&&Near(reservoir.ServiceLife,1.25f),"circuit fill and life");
        Check(!new FluidReservoir("other",10).Restore(reservoir.Save()),"foreign circuit rejected on load");
        var smallReservoir=new FluidReservoir("test.hyd",2);
        Check(smallReservoir.Restore(reservoir.Save()) && Near(smallReservoir.Amount,2),"restore respects smaller fluid capacity");
        fluid.ServiceLife=-1;
        Check(Invalid(()=>fluid.Check()),"invalid oil life rejected");
        fluid.ServiceLife=1;fluid.Kind="combustible";fluid.MJPerUnit=30;
        Check(Invalid(()=>fluid.Check()),"fluid circuit cannot burn as fuel");
        var shared=Grade("check.super");
        shared.Group="dv.diesel";
        shared.Licenses.All=new[]{"custom:premium"};
        shared.StockPriceFactor=1.2f;
        Api.RegisterFuel(shared);
        Check(entry.OnUpdate==null && entry.OnGUI==null && Api.GetFuelGroup("dv.diesel").Single()==shared,"shared grade activates no placement or UI");
        Check(SharedTerminal.Reject(shared.Id,"dv.diesel","dv.diesel",false)=="custom:premium","locked grade rejected");
        Api.RegisterLicense("premium",()=>true);
        Check(SharedTerminal.Reject(shared.Id,"dv.diesel","dv.diesel",false)==null,"license unlocks grade");
        Check(SharedTerminal.Reject(shared.Id,"dv.coal","dv.coal",false)!=null,"incompatible terminal rejected");
        Check(SharedTerminal.Reject("dv.diesel","dv.diesel","dv.diesel",true)!=null,"pending basket protected");
        Check(Near(SharedTerminal.Quote(10,shared),12) && SharedTerminal.Quote(0,shared)==0 && SharedTerminal.Quote(10,null)==10,"native pricing and free service");
        var bad=Grade("check.bad");bad.Group="dv.invalid";
        Check(Invalid(()=>bad.Check()),"unknown native group rejected");
        bad.Group="dv.coal";bad.Kind="electric";
        Check(Invalid(()=>bad.Check()),"electric coal rejected");
        foreach(var file in args.Where(x=>x.EndsWith(".json")))
        {
            Api.RegisterDefinitions(File.ReadAllText(file),Path.GetDirectoryName(file));
            Check(true,Path.GetFileName(file));
        }
        foreach(var s in Api.Stops.Values)
            Check(s.Native||Api.GetFuel(s.Fuel)!=null,"resolved "+s.Id);
        if(args.Contains("--patch"))
        {
            var harmony=new Harmony("local.betterfuelsapi.check");
            var methods=Harmony.GetAllPatchedMethods().ToArray();
            foreach(var method in methods) Console.WriteLine("BOUND "+method.DeclaringType.Name+"."+method.Name);
            Check(methods.Length>=18,"Harmony binding");
            DeliveryCheck.Test(harmony,Check);
            harmony.UnpatchAll(harmony.Id);
        }
        Console.WriteLine(passed+" checks passed.");
    }
}
