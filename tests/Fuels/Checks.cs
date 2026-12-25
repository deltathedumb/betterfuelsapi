using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using ServiceAPI;
using HarmonyLib;
using LocoSim.Implementations;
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
        var ux=ultra.EngineEffects();
        Check(Near(ux.Power,1.1) && Near(ux.Consumption,1.1/1.2) && Near(ux.Wear,.8) && Near(ux.Heat,.9) && Near(ux.Emissions,.8) && Near(ux.Starting,1),
            "automatic engine effects from energy");
        var weak=Grade("check.weak",32.4f); weak.Group="dv.diesel"; Api.RegisterFuel(weak);
        var wx=weak.EngineEffects();
        Check(Near(wx.Power,.95) && Near(wx.Consumption,.95/.9) && Near(wx.Wear,1.1) && Near(wx.Emissions,1.1),"weaker fuel costs power, fuel and wear");
        var late=Grade("check.late",36); late.Group="dv.diesel"; late.IgnitionC=500; Api.RegisterFuel(late);
        Check(Near(late.EngineEffects().Starting,.5) && shared.EngineEffects().IsStandard,"ignition temperature sets starting");
        var lump=Grade("check.lump",32); lump.Group="dv.coal"; lump.IgnitionC=420; Api.RegisterFuel(lump);
        Check(lump.EngineEffects().IsStandard,"standard coal has standard effects");
        ultra.Change(f=>f.Effects=new EngineEffect{Wear=.5f});
        Check(Near(ultra.EngineEffects().Wear,.5) && Near(ultra.EngineEffects().Power,1.1),"explicit effects override only what they set");
        Check(Invalid(()=>ultra.Change(f=>f.Effects=new EngineEffect{Wear=9})) && Near(ultra.EngineEffects().Wear,.5),"explicit effects validated");
        Api.SetAutomaticEngineEffects(false);
        Check(Near(ultra.EngineEffects().Power,1) && Near(ultra.EngineEffects().Wear,.5),"automatic engine effects can be turned off");
        Api.SetAutomaticEngineEffects(true);
        ultra.Change(f=>f.Effects=null);
        var parsed=Pack.Parse(@"{""Fuels"":[{""Id"":""check.json.fx"",""Name"":""FX"",""Group"":""dv.diesel"",""Price"":1,""MJPerUnit"":36,""Effects"":{""Wear"":0.7}}]}");
        Check(Near(parsed.Fuels[0].Effects.Wear.Value,.7),"effects read from JSON");
        Api.RegisterFuelAlias("check.old.ultra","check.ultra");
        Check(Api.GetFuel("check.old.ultra")==ultra && Invalid(()=>Api.RegisterFuelAlias("check.ultra","check.super")),"renamed fuel found by its old ID");
        Api.GetGroup("dv.oil").Drainable=false;
        Check(!Draining.CanDrain(DV.ThingTypes.ResourceType.Oil) && Draining.CanDrain(DV.ThingTypes.ResourceType.Fuel) && !Draining.CanDrain(DV.ThingTypes.ResourceType.Water),"groups control draining");
        Api.GetGroup("dv.oil").Drainable=true;
    }
    static T Blank<T>()=>(T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
    static void Set(object o,string field,object v)=>AccessTools.Field(o.GetType(),field).SetValue(o,v);
    static object Get(object o,string field)=>AccessTools.Field(o.GetType(),field).GetValue(o);
    static LocoSim.Implementations.Port Out(string name)=>new LocoSim.Implementations.Port("check",
        new LocoSim.Definitions.PortDefinition(LocoSim.Definitions.PortType.READONLY_OUT,LocoSim.Definitions.PortValueType.GENERIC,name));
    static LocoSim.Implementations.Port External(string name)=>new LocoSim.Implementations.Port("check",
        new LocoSim.Definitions.PortDefinition(LocoSim.Definitions.PortType.EXTERNAL_IN,LocoSim.Definitions.PortValueType.GENERIC,name));
    static LocoSim.Implementations.PortReference In(float value)
    { var r=Blank<LocoSim.Implementations.PortReference>(); Set(r,"defaultValue",value); return r; }
    // Runs the effect hooks against the game's own engine classes. Needs .NET Framework, where Harmony can
    // patch these methods, and the Unity null-check stub.
    static void Effects030()
    {
        var h=new Harmony("local.betterfuelsapi.effects");
        float clock=0; FuelEffects.Clock=()=>clock+=2;
        h.Patch(AccessTools.Method(typeof(UnityEngine.Object),"IsNativeObjectAlive"),prefix:new HarmonyMethod(typeof(DeliveryCheck),"Alive"));
        var tuned=Grade("check.tuned",36); tuned.Group="dv.diesel";
        tuned.Effects=new EngineEffect{Power=1,Consumption=.8f,Wear=.5f,Heat=1.2f,Starting=2,Emissions=.5f};
        Api.RegisterFuel(tuned);
        var loco=Blank<TrainCar>();
        EngineSounds.Delivered(loco,"dv.diesel","check.tuned",0,100);
        var e=Api.GetEngineEffects(loco);
        Check(Near(e.Consumption,.8) && Near(e.Wear,.5) && Near(e.Starting,2),"car effects from the grade in its tank");
        EngineSounds.Delivered(loco,"dv.diesel",null,100,100);
        Check(Near(Api.GetEngineEffects(loco).Wear,.75),"standard top-up halves the effects");
        EngineSounds.Delivered(loco,"dv.diesel","check.tuned",200,800);
        var d=Api.GetEngineEffects(loco);
        Check(Near(d.Wear,1+(.5-1)*.9),"larger refill of the grade raises its share");

        var engine=Blank<DieselEngineDirect>();
        Set(engine,"fuelInjection",2f); Set(engine,"engineRpmMin",300f); Set(engine,"engineOn",false);
        Set(engine,"fuelEnvDamage",Out("env")); Set(engine,"generatedEngineDamageReadOut",Out("dmg")); Set(engine,"heatOut",Out("heat"));
        engine.fuelEnvDamage.Value=4;
        FuelEffects.Own(engine,loco);
        var args=new object[]{engine,null};
        AccessTools.Method(typeof(FuelEffects.Diesel),"Prefix").Invoke(null,args);
        Check(args[1]!=null && Near((float)Get(engine,"fuelInjection"),2*d.Consumption) && Near((float)Get(engine,"engineRpmMin"),300/d.Starting),
            "diesel fuel use and starting set for the tick");
        engine.fuelEnvDamage.Value=10; engine.generatedEngineDamageReadOut.Value=2; engine.heatOut.Value=100;
        AccessTools.Method(typeof(FuelEffects.Diesel),"Postfix").Invoke(null,args);
        Check(Near(engine.generatedEngineDamageReadOut.Value,2*d.Wear) && Near(engine.heatOut.Value,100*d.Heat) && Near(engine.fuelEnvDamage.Value,4+6*d.Emissions),
            "diesel wear, heat and emissions scaled");
        AccessTools.Method(typeof(FuelEffects.Diesel),"Finalizer").Invoke(null,args);
        Check(Near((float)Get(engine,"fuelInjection"),2) && Near((float)Get(engine,"engineRpmMin"),300),"diesel fields restored after the tick");
        Set(engine,"engineOn",true);
        args=new object[]{engine,null};
        AccessTools.Method(typeof(FuelEffects.Diesel),"Prefix").Invoke(null,args);
        Check(Near((float)Get(engine,"engineRpmMin"),300),"running engine keeps its starting speed");
        AccessTools.Method(typeof(FuelEffects.Diesel),"Finalizer").Invoke(null,args);

        // A real firebox combustion step, with and without a grade.
        h.CreateClassProcessor(typeof(FuelEffects.Fire)).Patch();
        var dense=Grade("check.dense",38.4f); dense.Group="dv.coal"; Api.RegisterFuel(dense);
        var steam=Blank<TrainCar>(); Set(steam,"couplers",new Coupler[2]);
        Firebox Box()
        {
            var fire=Blank<Firebox>();
            foreach(var name in new[]{"intakeWaterContent","boilerPressure","forwardSpeed"}) Set(fire,name,In(0));
            Set(fire,"airFlow",In(50));
            foreach(var name in new[]{"heatReadOut","fireOnReadOut","oxygenAvailabilityReadOut","coalEnvDamage","temperatureReadOut","smokeDensityReadOut"})
                Set(fire,name,Out(name));
            fire.SetGameParams(new SimGameParams(true,true,true,1,1));
            Set(fire,"burnTime",20f); Set(fire,"maxCombustionRate",5f); Set(fire,"combustionRateSmoothTime",.1f);
            Set(fire,"startupMaxPressure",.5f); Set(fire,"efficiencyAtMaxCombustion",1f); Set(fire,"coalMass",40f);
            fire.fireOnReadOut.Value=1;
            FuelEffects.Own(fire,steam);
            AccessTools.Method(typeof(Firebox),"SimulateCombustion").Invoke(fire,new object[]{1f});
            return fire;
        }
        var stock=Box();
        EngineSounds.Delivered(steam,"dv.coal","check.dense",0,100);
        FuelEffects.Refresh(steam);
        var graded=Box();
        var c=Api.GetEngineEffects(steam);
        Check(stock.heatReadOut.Value>0 && Near(graded.heatReadOut.Value/stock.heatReadOut.Value,c.EnergyPerUnit) && Near(c.EnergyPerUnit,1.2),
            "firebox heat per kg follows coal energy");
        Check(Near(graded.coalEnvDamage.Value/stock.coalEnvDamage.Value,c.Emissions) && Near(c.Emissions,.8)
            && Near(graded.smokeDensityReadOut.Value,Math.Min(1,stock.smokeDensityReadOut.Value*c.Emissions)),"firebox pollution and smoke follow emissions");

        // The game's own sander, with and without a sand grade.
        h.CreateClassProcessor(typeof(Sanding.Flow)).Patch();
        var grit=new Fuel{Id="check.grit",Name="GRIT",Group="dv.sand",Price=1,SandEffect=new SandEffect{Grip=1.4f,Use=.5f}};
        Api.RegisterFuel(grit);
        var sanded=Blank<TrainCar>(); Set(sanded,"couplers",new Coupler[2]);
        var sander=Blank<Sander>();
        Set(sander,"sandConsumptionRate",5f); Set(sander,"sandCoeficientMax",1.5f); Set(sander,"sandFlow",1f);
        Set(sander,"sand",In(100)); Set(sander,"controlExtIn",External("control"));
        var used=External("used"); var drain=In(0); Set(drain,"writeAllowed",true); drain.SetPortReference(used); Set(sander,"sandConsumption",drain);
        Set(sander,"sandCoefReadOut",Out("coef")); Set(sander,"sandFlowReadOut",Out("flow"));
        sander.controlExtIn.ExternalValueUpdate(1); sander.SetGameParams(new SimGameParams(true,true,true,1,1));
        Sanding.Own(sander,sanded);
        (float Coef,float Used,float Flow) Sand()
        { Set(sander,"sandFlow",1f); Set(sander,"sandFlowVelocity",0f); sander.Tick(1); return (sander.sandCoefReadOut.Value,used.Value,sander.sandFlowReadOut.Value); }
        var plain=Sand();
        Check(Near(plain.Coef,1.5) && Near(plain.Used,5) && Api.GetSand(sanded).Fuel==null,"the game's sand is left alone");
        EngineSounds.Delivered(sanded,"dv.sand","check.grit",0,100);
        var gritty=Sand();
        Check(Near(gritty.Coef,1.7) && Near(gritty.Used,2.5) && Near(gritty.Flow,plain.Flow),"a sand grade changes the sander's grip and use");
        Check(Near(sander.sandCoeficientMax,1.5) && Near(sander.sandConsumptionRate,5),"sander settings restored after the tick");
        EngineSounds.Delivered(sanded,"dv.sand",null,100,100);
        Check(Near(Sand().Coef,1.6) && Near(Api.GetSand(sanded).Part,.5) && Near(Api.GetSand(sanded).Use,.75),"standard sand on top halves the effect");
        Check(EngineSounds.Current(sanded).Item1==null && Api.GetEngineEffects(sanded).IsStandard,"sand in the sandbox is not engine fuel");
        EngineSounds.Delivered(sanded,"dv.sand",null,0,100);
        Check(Near(Sand().Coef,1.5) && Api.GetSand(sanded).Fuel==null,"an emptied and refilled sandbox forgets the grade");
        h.UnpatchAll(h.Id);
    }
    // A fuel that decides per vehicle, as a mod would.
    sealed class BucketFuel : FuelGroup.FuelType
    {
        public override FuelFeed FuelFeedSetup(TrainCar car)=>car?FuelFeed.LeverOnly:throw new InvalidOperationException("no car");
    }
    static TrainCar CarOf(string livery)
    {
        var car=(TrainCar)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(TrainCar));
        car.carLivery=(DV.ThingTypes.TrainCarLivery)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(DV.ThingTypes.TrainCarLivery));
        car.carLivery.id=livery;
        return car;
    }
    // Needs the Unity null-check stub.
    static void Feeds030()
    {
        const string oil="check.fueloil.light";
        var plain=CarOf("check.plain"); var own=CarOf("check.own");
        Check(Api.GetFuelFeed(oil,null)==FuelFeed.Hose && Api.GetFuelFeed(oil,plain)==FuelFeed.Hose,"a new liquid needs a hose");
        var wood=Grade("check.wood"); wood.Unit="kg"; wood.Group="check.woodgroup"; Api.RegisterFuel(wood);
        Check(Api.GetFuelFeed(wood.Id,plain)==FuelFeed.Spout,"a new solid needs a spout");
        Check(Api.GetFuelFeed("check.super",plain)==FuelFeed.Terminal && Api.GetFuelFeed("dv.oil",plain)==FuelFeed.Terminal && Api.GetFuelFeed("nothing",plain)==FuelFeed.Terminal,"native terminals and their grades keep their own equipment");
        Api.GetGroup("check.woodgroup").Feed=FuelFeed.LeverOnly;
        Check(Api.GetFuelFeed(wood.Id,plain)==FuelFeed.LeverOnly,"group setting used");
        wood.Change(f=>f.Feed=FuelFeed.Hose);
        Check(Api.GetFuelFeed(wood.Id,plain)==FuelFeed.Hose && Invalid(()=>wood.Change(f=>f.Feed=(FuelFeed)9)) && wood.Feed==FuelFeed.Hose,"fuel setting beats its group, bad value rolled back");
        var bucket=new BucketFuel{Id="check.bucket",Name="BUCKET",Unit="L",Price=1,MJPerUnit=30,Group="check.fueloil"};
        Api.RegisterFuel(bucket);
        Check(Api.GetFuelFeed(bucket.Id,plain)==FuelFeed.LeverOnly,"FuelFeedSetup override used");
        Check(Api.GetFuelFeed(bucket.Id,null)==FuelFeed.Terminal,"a failing override falls back to the terminal");
        var woods=Api.GetGroup("check.woodgroup");
        Check(Feeds.HoseId(wood)==null && Feeds.HoseId(Api.GetFuel(oil))==null,"new fuels have a hose of their own");
        woods.Hose="check.hose";
        Check(Feeds.HoseId(wood)=="check.hose","a group can name its own hose");
        wood.Change(f=>f.Hose="check.other");
        Check(Feeds.HoseId(wood)=="check.other" && Invalid(()=>wood.Change(f=>f.Hose="bad id!")) && wood.Hose=="check.other","a fuel can name another, bad ID rolled back");
        var piped=Grade("check.piped"); piped.Group="dv.diesel"; piped.Hose="check.hose";
        Check(Invalid(()=>piped.Check()) && Invalid(()=>Api.GetGroup("dv.diesel").Hose="check.hose") && Invalid(()=>woods.Hose="bad id!"),"native groups keep their terminal's hose");
        var oils=Api.GetGroup("dv.oil");
        oils.Feed=FuelFeed.Hose;
        Check(Api.GetFuelFeed("dv.oil",plain)==FuelFeed.Hose,"a native group can be given a hose");
        oils.Feed=null;
        Func<string,bool> has=x=>x!=null;
        Check(Feeds.Route(new[]{"oil",null,null},1,has).SequenceEqual(new[]{null,"oil",null}) && Feeds.Route(new[]{null,"diesel",null},0,has).SequenceEqual(new[]{"diesel",null,null})
            && Feeds.Route(new[]{null,"diesel",null},1,has)[1]=="diesel" && Feeds.Route(new[]{"oil",null,null},-1,has)[0]=="oil","a terminal keeps its flow sound however it is connected");
        // The vehicle has the last word.
        Api.Install(Pack.Parse(CustomCars.Prepare(@"{""Feeds"":[{""Group"":""check.fueloil"",""Feed"":""LeverOnly""},{""Group"":""dv.diesel"",""Feed"":""LeverOnly"",""Liveries"":[""CheckCar""]}]}",
            new List<(string Car,List<string> Liveries)>{("CheckCar",new List<string>{"check.own"}),("CheckTender",new List<string>{"check.tender"})})),null);
        Check(Api.GetFuelFeed(oil,own)==FuelFeed.LeverOnly && Api.GetFuelFeed(oil,CarOf("check.tender"))==FuelFeed.LeverOnly && Api.GetFuelFeed(oil,plain)==FuelFeed.Hose,"CCL pack overrides a group for its own cars only");
        Check(Api.GetFuelFeed("dv.diesel",own)==FuelFeed.LeverOnly && Api.GetFuelFeed("check.super",own)==FuelFeed.LeverOnly && Api.GetFuelFeed("dv.diesel",CarOf("check.tender"))==FuelFeed.Terminal,"CCL pack overrides native terminals and their grades");
        Api.RegisterFeed(new FeedSpec{Fuel=oil,Liveries=new[]{"check.own"},FuelFeedSetup=c=>c==own?FuelFeed.Spout:FuelFeed.Hose});
        Check(Api.GetFuelFeed(oil,own)==FuelFeed.Spout && Api.GetFuelFeed(bucket.Id,own)==FuelFeed.LeverOnly,"a car's rule for one fuel beats its rule for the group, and can be code");
        Check(Invalid(()=>Api.RegisterFeed(new FeedSpec{Fuel=oil,Liveries=new[]{"check.new","check.own"},Feed=FuelFeed.Hose})) && !Api.HasFeed("check.new",oil),"duplicate feed rejected whole");
        Check(Invalid(()=>Pack.Parse(@"{""Feeds"":[{""Fuel"":""a"",""Feed"":""Funnel"",""Liveries"":[""x""]}]}")) && Invalid(()=>Pack.Parse(@"{""Feeds"":[{""Fuel"":""a"",""Group"":""b"",""Feed"":""Hose"",""Liveries"":[""x""]}]}"))
            && Invalid(()=>Pack.Parse(@"{""Feeds"":[{""Fuel"":""a"",""Liveries"":[""x""]}]}")) && Invalid(()=>Pack.Parse(@"{""Feeds"":[{""Fuel"":""a"",""Feed"":""Hose""}]}")),"bad feeds rejected");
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
        // The rest of Main.Load adds the terminal builder to the game, which tests/Stops covers.
        AccessTools.Field(typeof(ServiceAPI.Main),"mod").SetValue(null,entry); ServiceAPI.Main.LoadFuels();
        bool Idle()=>!(bool)AccessTools.Field(typeof(ServiceAPI.Main),"ticking").GetValue(null);
        Check(Idle() && !DebugPanel.Enabled && Api.Models.Count==0,"without a fuel: no polling, equipment or debug panel");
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
        Check(Idle() && Api.GetFuelGroup("dv.diesel").Single()==shared,"shared grade activates no placement or extra UI");
        Check(SharedTerminal.Reject(shared.Id,"dv.diesel","dv.diesel",false)=="Needs premium","locked grade rejected, by the name of its license");
        var dieselGroup=Api.GetGroup("dv.diesel");
        Check(Invalid(()=>dieselGroup.StandardName="A NAME FAR TOO LONG FOR IT") && dieselGroup.StandardName==null,"standard name limited to 18 characters");
        dieselGroup.StandardName="DIESEL B7";
        Check(dieselGroup.StandardName=="DIESEL B7" && Api.FillingGrade==null,"standard name set, no debug fill in progress");
        dieselGroup.StandardName=null;
        var oilGroup=Api.GetGroup("dv.oil");
        Check(Invalid(()=>oilGroup.SteamStandardName="A NAME FAR TOO LONG FOR IT"),"steam standard name limited to 18 characters");
        oilGroup.StandardName="ENGINE OIL 15W-40"; oilGroup.SteamStandardName="STEAM CYLINDER OIL";
        Check(oilGroup.StandardNameFor(null)=="ENGINE OIL 15W-40" && !Api.IsSteam(null),"no vehicle gets the ordinary standard name");
        oilGroup.StandardName=null; oilGroup.SteamStandardName=null;
        var dieselOnly=Grade("check.dieseloil"); dieselOnly.ForEngine="Diesel";
        var badEngine=Grade("check.badengine"); badEngine.ForEngine="Electric";
        Check(Invalid(()=>Api.RegisterFuel(badEngine)) && dieselOnly.RefuseFor(null)==null,"ForEngine validated, no vehicle refuses nothing");
        Check(SharedTerminal.Reject(shared.Id,"dv.diesel","dv.diesel",false)?.StartsWith("Needs ")==true,"a locked grade says what it needs");
        Api.RegisterLicense("premium",()=>true);
        var modded=Grade("check.modded"); modded.Licenses=new LicenseRule{All=new[]{"general:JNR D51"}}; modded.Check();
        modded.Licenses=new LicenseRule{All=new[]{"general: D51"}}; Check(Invalid(()=>modded.Check()),"licenses from mods can have spaces in their ID, not around it");
        Check(SharedTerminal.Reject(shared.Id,"dv.diesel","dv.diesel",false)==null,"license unlocks grade");
        Check(SharedTerminal.Reject(shared.Id,"dv.coal","dv.coal",false)!=null,"incompatible terminal rejected");
        Check(SharedTerminal.Reject("dv.diesel","dv.diesel","dv.diesel",true)!=null,"pending basket protected");
        Check(Near(SharedTerminal.Quote(10,shared),12) && SharedTerminal.Quote(0,shared)==0 && SharedTerminal.Quote(10,null)==10,"native pricing and free service");
        var bad=Grade("check.bad");bad.Group="dv.invalid";
        Check(Invalid(()=>bad.Check()),"unknown native group rejected");
        bad.Group="dv.coal";bad.Kind="electric";
        Check(Invalid(()=>bad.Check()),"electric coal rejected");
        // Sand grades: the same knob, yards, price, license and stock as diesel and oil grades.
        var sands=Pack.Parse(@"{""Fuels"":[{""Id"":""check.sand.fine"",""Group"":""dv.sand"",""Name"":""FINE SAND"",""Price"":1,""StockPriceFactor"":0.8,""TerminalYards"":[""SM""]},
            {""Id"":""check.sand.silica"",""Group"":""dv.sand"",""Name"":""SILICA SAND"",""Price"":1,""StockPriceFactor"":1.4,""TerminalYards"":[""SM"",""HB""]}]}").Fuels;
        foreach(var s in sands)Api.RegisterFuel(s);
        Check(sands.All(s=>s.Kind=="inert" && s.Unit=="kg" && s.Dedicated),"sand grades take the sand group's kind and unit");
        Check(GradeKnobs.Plan("dv.sand","SM").Select(f=>f.Id).SequenceEqual(new[]{"check.sand.fine","check.sand.silica"})
            && GradeKnobs.Plan("dv.sand","HB").Single().Id=="check.sand.silica" && !GradeKnobs.Plan("dv.sand","MF").Any(),"each yard's sand knob has its own grades");
        Check(SharedTerminal.Reject("check.sand.fine","dv.sand","dv.sand",false,"SM")==null && SharedTerminal.Reject("check.sand.fine","dv.sand","dv.sand",false,"HB")!=null
            && SharedTerminal.Reject("check.sand.fine","dv.oil","dv.oil",false,"SM")!=null,"sand sold only at its yards and only at sand terminals");
        Check(Near(SharedTerminal.Quote(10,sands[0]),8) && Near(SharedTerminal.Quote(10,sands[1]),14) && sands[1].Label()=="SILICA SAND","sand grades have their own price and label");
        var gritty=Pack.Parse(@"{""Fuels"":[{""Id"":""check.sand.json"",""Group"":""dv.sand"",""Name"":""J"",""Price"":1,""SandEffect"":{""Grip"":1.2}}]}").Fuels[0];
        gritty.Check();
        Check(Near(gritty.SandEffect.Grip.Value,1.2) && gritty.SandEffect.Use==null && Invalid(()=>gritty.Change(f=>f.SandEffect=new SandEffect{Grip=9}))
            && Invalid(()=>shared.Change(f=>f.SandEffect=new SandEffect{Grip=1.1f})) && shared.SandEffect==null,"sand effects read from JSON, checked, and only for sand");
        Check(sands[0].EngineEffects().IsStandard && Near(sands[0].EngineSoundEffect().Pitch,1),"sand leaves the engine alone");
        Groups030(shared);
        if(args.Contains("--shares"))
        {
            // Engine and station hooks call Unity native code and install only in the game. The share
            // tracker needs only Unity's null check, stubbed here as in DeliveryCheck.
            var stub=new Harmony("local.betterfuelsapi.shares");
            stub.Patch(AccessTools.Method(typeof(UnityEngine.Object),"IsNativeObjectAlive"),prefix:new HarmonyMethod(typeof(DeliveryCheck),"Alive"));
            Shares030();
            Feeds030();
            DrainCheck.Test(stub,Check);
            // Where each terminal ends up, in bays from the car selector, for an order and a space before some of them.
            // The fluid tank selector takes 1. The game's row: electrical, mechanical, wheels, body, oil, sand and diesel.
            float[] Row(float room,int[] order,float[] before,float[] outlet)=>FluidSelector.Moves(room,1,order.Select((x,i)=>i+1f).ToList(),order,before,outlet).Select((by,i)=>i+1+by).ToArray();
            bool Same(float[] a,params float[] b)=>a.Length==b.Length && a.Zip(b,(x,y)=>Near(x,y)).All(x=>x);
            var same=new[]{0,1,2,3,4,5,6}; var sand=new[]{0,1,2,3,5,4,6}; var none=new float[7]; var gap=new[]{0f,0,0,0,.5f,0,0};
            Check(Same(Row(1,same,none,none),2,3,4,5,6,7,8),"the row makes room for the selector and stays as the game has it");
            Check(Same(Row(1,sand,gap,none),2,3,4,5,7.5f,6,8.5f),"a layout can put sand by the repairs, then a gap, oil and diesel");
            // Oil getting its own outlet, 0.99 of a metre wide: only what stands to its right moves.
            Check(Same(Row(1,sand,gap,new[]{0f,0,0,0,3,0,0}),2,3,4,5,7.5f,6,11.5f),"an outlet pushes the fuels after it along");
            Check(Same(Row(0,new[]{0,1,2},new float[3],new[]{0f,3,0}),1,2,6),"and without the selector nothing else moves");
            Check(Invalid(()=>Api.SetContents(null,"dv.diesel",2)) && Invalid(()=>Api.SetContents(null,"check.fueloil",.5f)) && Invalid(()=>Api.SetContents(null,"dv.coal",.5f,"check.super"))
                && !Api.SetContents(null,"dv.diesel",.5f) && Api.GetContents(null,"dv.diesel")==null,"tank contents validated");
            Check(Invalid(()=>Api.EnableDraining(new DrainOptions{RatePerSecond=0})) && Invalid(()=>Api.EnableDraining(new DrainOptions{PauseSeconds=-1})),"drain options validated");
            stub.UnpatchAll(stub.Id);
        }
        CustomCars030();
        if(args.Contains("--sim")) Effects030();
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

// Stand-in for the CCL type of the same name, which ServiceAPI reads by reflection.
namespace CCL.Importer
{
    class LoadedModSettings
    {
        public List<(string,List<string>)> Ids;
        public LoadedModSettings(List<(string,List<string>)> ids){ Ids=ids; }
        public void Draw(UnityModManagerNet.UnityModManager.ModEntry mod){}
    }
}
