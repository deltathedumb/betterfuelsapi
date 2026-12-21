using System.Collections.Generic;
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
    // A group whose hooks are overridden, as a mod would.
    sealed class PricedGroup : CustomGroup
    {
        public PricedGroup():base("check.priced","combustible"){ ReferenceMJ=40; }
        public override float Quote(float stockPrice,FuelType f)=>7;
        public override string Label(FuelType f)=>"P-"+f.Name;
        public override bool Sells(FuelType f,string yard)=>yard=="HB";
        public override string Validate(FuelType f)=>f.Price>100?"too dear":null;
    }
    static void Groups030(FuelGroup.FuelType shared)
    {
        var diesel=Api.GetGroup("dv.diesel");
        Check(diesel is DieselGroup && diesel.Kind=="combustible" && diesel.Slot==DV.ThingTypes.ResourceType.Fuel && diesel.ReferenceMJ==36
            && Api.GetGroup("dv.coal").ReferenceMJ==32 && Api.GetGroup("dv.charge").Kind=="electric" && Api.FuelGroups.Count()>=6,"built-in groups");
        Check(shared.GroupInfo==diesel && diesel.Types.Contains(shared),"type belongs to its group");
        Check(Invalid(()=>shared.Id="check.renamed") && Invalid(()=>shared.Group="dv.coal") && Invalid(()=>shared.Kind="inert") && shared.Id=="check.super","core fields locked after registration");
        int raised=0; Api.FuelChanged+=f=>{ if(f==shared)raised++; };
        Check(Invalid(()=>shared.Change(f=>f.Price=-5)) && shared.Price==3 && raised==0,"invalid change rolled back");
        Check(Invalid(()=>shared.Change(f=>{ f.Price=9; f.Group="dv.coal"; })) && shared.Price==3 && shared.Group=="dv.diesel","core change inside an edit rolled back");
        shared.Change(f=>{ f.Price=4; f.TerminalYards=new[]{"HB"}; });
        Check(shared.Price==4 && shared.OfferedAt("hb") && !shared.OfferedAt("MF") && raised==1,"valid change applied and announced");
        shared.Change(f=>{ f.Price=3; f.TerminalYards=null; });
        var oil=new FuelGroup.FuelType{Id="check.oil.default",Name="OIL",Group="dv.oil",Price=1};
        oil.Check();
        Check(oil.Kind=="inert" && oil.Unit=="L","kind and unit default to the group");
        // Yard grades of new groups need station hooks, which only install inside the game.
        var light=Grade("check.fueloil.light",40); light.Group="check.fueloil";
        Api.RegisterFuel(light);
        var made=Api.GetGroup("check.fueloil");
        Check(made is CustomGroup && !made.Native && made.Kind=="combustible" && made.CabinetTemplate==DV.ThingTypes.ResourceType.Fuel,"new group created by its first fuel");
        var spark=Grade("check.fueloil.spark"); spark.Group="check.fueloil"; spark.Kind="electric";
        Check(Invalid(()=>Api.RegisterFuel(spark)) && Api.GetFuel("check.fueloil.spark")==null,"kind must match the group");
        var ghost=Grade("check.ghost.fuel"); ghost.Group="check.ghost"; ghost.Price=-1;
        Check(Invalid(()=>Api.RegisterFuel(ghost)) && Api.GetGroup("check.ghost")==null,"failed first fuel leaves no group behind");
        Check(Invalid(()=>Api.RegisterFuelGroup(new CustomGroup("check.fueloil"))) && Invalid(()=>new CustomGroup("dv.fake")),"groups cannot be replaced or use dv.");
        Api.RegisterFuelGroup(new PricedGroup());
        var priced=Grade("check.priced.a",44); priced.Group="check.priced";
        Api.RegisterFuel(priced);
        priced.TerminalYards=new[]{"MF"};
        Check(Near(SharedTerminal.Quote(10,priced),7) && priced.Label()=="P-check.priced.a" && priced.OfferedAt("HB") && !priced.OfferedAt("MF"),"group hooks override price, label and yards");
        Check(Invalid(()=>priced.Change(f=>f.Price=500)) && priced.Price==3,"group validation applies to changes");
        Check(Near(priced.Quality(),1.1),"quality uses the group's reference energy");
        var ultra=Grade("check.ultra",43.2f); ultra.Group="dv.diesel"; Api.RegisterFuel(ultra);
        var (p,v)=ultra.EngineSoundEffect();
        Check(Near(p,1.08) && Near(v,.84),"automatic engine sound from energy");
        var (sp,sv)=shared.EngineSoundEffect();
        Check(Near(sp,1) && Near(sv,1),"standard energy leaves engine sound alone");
        ultra.Change(f=>f.EngineSound=new EngineSound{Pitch=.9f});
        Check(Near(ultra.EngineSoundEffect().Pitch,.9) && Near(ultra.EngineSoundEffect().Volume,.84),"explicit engine sound overrides only what it sets");
        Api.SetAutomaticEngineSounds(false);
        Check(Near(ultra.EngineSoundEffect().Volume,1) && Near(ultra.EngineSoundEffect().Pitch,.9),"automatic engine sound can be turned off");
        Api.SetAutomaticEngineSounds(true);
        diesel.PitchPerQuality=.5f;
        Check(Near(Api.GetEngineSoundEffect(Grade("check.loose",43.2f)).Pitch,1),"ungrouped fuel has no automatic engine sound");
        ultra.Change(f=>f.EngineSound=null);
        Check(Near(ultra.EngineSoundEffect().Pitch,1.1),"built-in group settings are changeable");
        diesel.PitchPerQuality=.4f;
        Check(Invalid(()=>diesel.ReferenceMJ=-1) && diesel.ReferenceMJ==36,"group settings validated");
        Check(ultra.EngineSoundPorts.SequenceEqual(new[]{"de.RPM_NORMALIZED","de.FUEL_CONSUMPTION_NORMALIZED"})
            && Api.GetGroup("dv.coal").EngineSoundPorts.Contains("firebox.COMBUSTION_RATE_NORMALIZED"),"engine sound ports from the game");
        Api.GetGroup("dv.oil").Drainable=false;
        Check(!Draining.CanDrain(DV.ThingTypes.ResourceType.Oil) && Draining.CanDrain(DV.ThingTypes.ResourceType.Fuel) && !Draining.CanDrain(DV.ThingTypes.ResourceType.Water),"groups control draining");
        Api.GetGroup("dv.oil").Drainable=true;
    }
    static readonly List<(string Car,List<string> Liveries)> ExampleCars=new List<(string,List<string>)>{
        ("ExampleOilLoco",new List<string>{"ExampleOilLoco","ExampleOilLocoGreen"}),
        ("ExampleOilTender",new List<string>{"ExampleOilTender"})};
    static void CustomCars030()
    {
        var json=CustomCars.Prepare(@"{""Tanks"":[{""Fuel"":""check.super"",""Capacity"":10},
            {""Fuel"":""check.oil.default"",""Capacity"":5,""Liveries"":[]},
            {""Fuel"":""check.fueloil.light"",""Capacity"":5,""Liveries"":[""ExampleOilTender"",""DE2""]}],
            ""Engines"":[{""Liveries"":[""ExampleOilLoco""]}]}",ExampleCars);
        var root=Newtonsoft.Json.Linq.JObject.Parse(json);
        string[] L(string path)=>root.SelectToken(path).Select(x=>(string)x).ToArray();
        Check(L("Tanks[0].Liveries").SequenceEqual(new[]{"ExampleOilLoco","ExampleOilLocoGreen","ExampleOilTender"})
            && L("Tanks[1].Liveries").Length==3,"CCL pack without liveries covers every livery in the mod");
        Check(L("Tanks[2].Liveries").SequenceEqual(new[]{"ExampleOilTender","DE2"}),"CCL pack keeps livery ids it names");
        Check(L("Engines[0].Liveries").SequenceEqual(new[]{"ExampleOilLoco","ExampleOilLocoGreen"}),"CCL car id expands to its liveries");
        var entry=(UnityModManagerNet.UnityModManager.ModEntry)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(UnityModManagerNet.UnityModManager.ModEntry));
        entry.OnGUI+=_=>{};
        entry.OnGUI+=new CCL.Importer.LoadedModSettings(ExampleCars.Select(c=>(c.Car,c.Liveries)).ToList()).Draw;
        var read=CustomCars.Cars(entry);
        Check(read.Count==2 && read[0].Car=="ExampleOilLoco" && read[0].Liveries.Count==2 && read[1].Liveries[0]=="ExampleOilTender","CCL car list read from the mod's settings");
        Check(Invalid(()=>CustomCars.Prepare("[]",ExampleCars)) && Invalid(()=>CustomCars.Prepare("{\"Tanks\":[{}]}x",ExampleCars)),"CCL pack must be one JSON object");
    }
    // Needs the Unity null-check stub installed by DeliveryCheck.
    static void Shares030()
    {
        var car=(TrainCar)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(TrainCar));
        EngineSounds.Delivered(car,"dv.diesel","check.ultra",0,100);
        var (f,part)=EngineSounds.Current(car);
        Check(f?.Id=="check.ultra" && Near(part,1),"delivery into an empty tank");
        EngineSounds.Delivered(car,"dv.diesel",null,100,100);
        Check(Near(EngineSounds.Current(car).Item2,.5),"standard top-up dilutes the grade");
        EngineSounds.Delivered(car,"dv.diesel","check.super",200,30);
        (f,part)=EngineSounds.Current(car);
        Check(f?.Id=="check.ultra" && Near(part,100f/230),"a smaller different grade keeps the larger share");
        EngineSounds.Delivered(car,"dv.diesel","check.super",230,400);
        (f,part)=EngineSounds.Current(car);
        Check(f?.Id=="check.super" && Near(part,400f/630),"a larger different grade takes over");
        EngineSounds.Delivered(car,"dv.oil","check.oil.default",0,10);
        Check(EngineSounds.Current(car).Item1?.Id=="check.super","oil deliveries do not count as engine fuel");
    }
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
        Groups030(shared);
        if(args.Contains("--shares"))
        {
            // Engine and station hooks call Unity native code and install only in the game. The share
            // tracker needs only Unity's null check, stubbed here as in DeliveryCheck.
            var stub=new Harmony("local.betterfuelsapi.shares");
            stub.Patch(AccessTools.Method(typeof(UnityEngine.Object),"IsNativeObjectAlive"),prefix:new HarmonyMethod(typeof(DeliveryCheck),"Alive"));
            Shares030();
            stub.UnpatchAll(stub.Id);
        }
        CustomCars030();
        if(args.Contains("--parse-only"))
        {
            // Parse and validate every pack without installing game hooks.
            foreach(var file in args.Where(x=>x.EndsWith(".json")))
            {
                var json=File.ReadAllText(file);
                // A CCL car pack gets its liveries from the cars CCL loaded from the same mod.
                if(Path.GetFileName(file)==CustomCars.FileName) json=CustomCars.Prepare(json,ExampleCars);
                var pack=Pack.Parse(json);
                Check(pack.Fuels.All(f=>f is FuelGroup.FuelType),"parsed "+Path.GetFileName(file));
            }
            Console.WriteLine(passed+" checks passed.");
            return;
        }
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
            Shares030();
            harmony.UnpatchAll(harmony.Id);
        }
        Console.WriteLine(passed+" checks passed.");
    }
}

// Stand-in for the CCL type of the same name, which BetterFuelsApi reads by reflection.
namespace CCL.Importer
{
    class LoadedModSettings
    {
        public List<(string,List<string>)> Ids;
        public LoadedModSettings(List<(string,List<string>)> ids){ Ids=ids; }
        public void Draw(UnityModManagerNet.UnityModManager.ModEntry mod){}
    }
}
