using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using DV.Simulation.Cars;
using LocoSim.Implementations;
using LocoSim.Definitions;
using LocoSim.Resources;
using UnityEngine;

namespace BetterFuelsApi
{
    // A profile is scoped to explicitly named liveries. No global changes to stock fuels.
    public sealed class EngineSpec
    {
        public string[] Liveries=Array.Empty<string>(), DieselPriority=Array.Empty<string>();
        public string DieselProfile, CoalProfile;
        public float CompressionC=460, CoalIgniterC=650, ReferenceMJ=36, MaxPowerRatio=1.3f;
        public bool Fallback=true;
        internal void Check()
        {
            if(Liveries.Length==0 || Liveries.Any(string.IsNullOrWhiteSpace)||!Rules.Finite(CompressionC)||
               !Rules.Finite(CoalIgniterC)||!Rules.Positive(ReferenceMJ)||!Rules.Positive(MaxPowerRatio))
                throw new ArgumentException("Invalid engine specification");
            foreach(string id in DieselPriority.Concat(new[]{DieselProfile,CoalProfile}).Where(x=>x!=null))
            {
                Rules.Id(id);
                if (id.StartsWith("dv.")) throw new ArgumentException("Expected custom fuel profile "+id);
            }
            if (DieselPriority.Any(string.IsNullOrEmpty))throw new ArgumentException("Missing diesel grade");
        }
    }

    public static partial class Api
    {
        internal static readonly Dictionary<string,EngineSpec> Engines=new Dictionary<string,EngineSpec>();
        public static void RegisterEngine(EngineSpec spec)
        {
            spec.Check();
            Main.EnginesForCars();
            foreach(string livery in spec.Liveries) Engines.Add(livery,spec);
        }
        public static float StockEnergyMJ(TrainCar car,string id)
        {
            if(!car || !car.carLivery || !car.SimController) return 0;
            var controller=car.SimController.resourceContainerController;
            if(controller==null || (id!="dv.coal" && id!="dv.diesel")) return 0;
            Engines.TryGetValue(car.carLivery.id,out var spec);
            bool coal=id=="dv.coal";
            string profile=coal?spec?.CoalProfile:spec?.DieselProfile;
            float energy=profile==null?(coal?32:spec?.ReferenceMJ??36):GetFuel(profile)?.MJPerUnit??0;
            float units=0;
            foreach(var r in controller.resourceContainers)
                if (r.resourceType==(coal?ResourceContainerType.COAL:ResourceContainerType.FUEL)) units+=r.amountReadOut.Value;
            return units*energy;
        }
    }
    internal static class Engines
    {
        sealed class Coal
        {
            internal EngineSpec Spec;
            internal FuelType Profile;
            internal bool Igniting;
        }
        static readonly ConditionalWeakTable<Firebox,Coal> Coals=new ConditionalWeakTable<Firebox,Coal>();
        static readonly ConditionalWeakTable<SimComponent,Drive> Diesels=new ConditionalWeakTable<SimComponent,Drive>();
        [HarmonyPatch(typeof(SimController),"Initialize")]
        internal static class Install
        {
            static void Postfix(SimController __instance,TrainCar trainCar)
            {
                if (!trainCar || !trainCar.carLivery || !Api.Engines.TryGetValue(trainCar.carLivery.id,out var spec)) return;
                foreach(var part in __instance.simFlow.OrderedSimComps)
                {
                    try
                    {
                        if(part is Firebox box && spec.CoalProfile!=null)
                        {
                            var profile=Api.GetFuel(spec.CoalProfile);
                            if(profile==null || !profile.Combustible) throw new ArgumentException("Missing combustible coal profile");
                            Coals.Remove(box); Coals.Add(box,new Coal{Spec=spec,Profile=profile});
                        }
                        if(spec.DieselPriority.Length==0 && spec.DieselProfile==null)continue;
                        if(part is DieselEngineDirect || part is DieselEngineDirectDrive || part is DieselEnginePowerSource)
                        {
                            Diesels.Remove(part); Diesels.Add(part,new Drive(part,trainCar,spec));
                        }
                    } catch(Exception ex){Main.WarnOnce("Engine binding: "+ex.Message);}
                }
            }
        }
        [HarmonyPatch(typeof(Firebox),"CheckIgnition")]
        internal static class CoalStart
        {
            static void Prefix(Firebox __instance)
            {
                if(Coals.TryGetValue(__instance,out var c))c.Igniting=__instance.ignitionExtIn.Value>=1;
            }
        }
        [HarmonyPatch(typeof(Firebox),"SimulateCombustion")]
        internal static class CoalHeat
        {
            static void Prefix(Firebox __instance)
            {
                if(!Coals.TryGetValue(__instance,out var c))return;
                var f=c.Profile;
                float temp=__instance.temperatureReadOut.Value;
                if(c.Igniting) temp=Math.Max(temp,c.Spec.CoalIgniterC);
                if(temp<(c.Igniting?f.IgnitionC:f.SustainC)) __instance.fireOnReadOut.Value=0;
            }
            static void Postfix(Firebox __instance)
            {
                if(!Coals.TryGetValue(__instance,out var c))return;
                var f=c.Profile;
                float limit=f.MaxBurnPerSecond;
                if(f.AirKgPerUnit>0)limit=Math.Min(limit,Math.Max(0,__instance.airFlow.Value)/f.AirKgPerUnit);
                __instance.heatReadOut.Value=Math.Min(__instance.heatReadOut.Value/32000000f,limit)*f.MJPerUnit*1000000*f.Efficiency;
            }
        }

        internal static bool Handles(SimComponent part)=>part is Firebox box?Coals.TryGetValue(box,out _):Diesels.TryGetValue(part,out _);
        internal static float EquivalentUnits(FuelType f,EngineSpec spec) =>
            f.Combustible ? f.MJPerUnit*f.Efficiency/(spec.ReferenceMJ*Math.Min(f.PowerRatio,spec.MaxPowerRatio)) : 0;
        sealed class Drive
        {
            static readonly AccessTools.FieldRef<PortReference,Port> Link=AccessTools.FieldRefAccess<PortReference,Port>("port");
            static readonly AccessTools.FieldRef<DieselEngineDirect,AnimationCurve> Curve=AccessTools.FieldRefAccess<DieselEngineDirect,AnimationCurve>("rpmToPowerCurve");
            readonly TrainCar car;
            readonly EngineSpec spec;
            readonly PortReference supply,consumption,temp;
            readonly Port engineOn,output;
            readonly DieselEngineDirect direct;
            readonly Port proxyAmount=new Port("BetterFuelsApi",new PortDefinition(PortType.READONLY_OUT,PortValueType.FUEL,"LEVEL"));
            readonly Port proxyUsed=new Port("BetterFuelsApi",new PortDefinition(PortType.EXTERNAL_IN,PortValueType.FUEL,"USED"));
            Port originalAmount,originalUsed;
            AnimationCurve originalCurve,scaledCurve;
            float curveScale,scale,ratio,previousScale=1;
            bool redirected;
            Tank tank;
            public Drive(SimComponent part,TrainCar car,EngineSpec spec)
            {
                this.car=car;this.spec=spec;
                if(part is DieselEngineDirect a)
                {direct=a;supply=a.fuel;consumption=a.fuelConsumption;temp=a.temperature;engineOn=a.engineOnReadOut;}
                else if(part is DieselEngineDirectDrive b)
                {supply=b.fuel;consumption=b.fuelConsumption;temp=b.temperature;engineOn=b.engineOnReadOut;output=b.powerOut;}
                else
                {var d=(DieselEnginePowerSource)part;supply=d.fuel;consumption=d.fuelConsumption;temp=d.temperature;engineOn=d.engineOnReadOut;output=d.powerOut;}
            }
            internal bool Begin(float dt)
            {
                if(!car||dt<=0||redirected)return false;
                if(output!=null && previousScale!=1){output.Value/=previousScale;previousScale=1;}
                tank=null;
                foreach(var id in spec.DieselPriority)
                {
                    var t=Api.GetTank(car,id);
                    if(t!=null && t.Amount>0 && t.Fuel.Combustible){tank=t;break;}
                }
                if(tank==null && spec.Fallback && spec.DieselProfile==null)return false;
                var f=tank?.Fuel??(spec.Fallback && spec.DieselProfile!=null?Api.GetFuel(spec.DieselProfile):null);
                float available=tank?.Amount??supply.Value;
                ratio=scale=1;
                if(f==null || !f.Combustible || temp.Value+spec.CompressionC<(engineOn.Value>0?f.SustainC:f.IgnitionC))
                    available=0;
                else
                {
                    scale=Math.Min(f.PowerRatio,spec.MaxPowerRatio);
                    ratio=EquivalentUnits(f,spec);
                    available=Math.Min(available,f.MaxBurnPerSecond*dt)*ratio;
                }
                proxyAmount.Value=available;proxyUsed.Value=0;
                originalAmount=Link(supply);originalUsed=Link(consumption);
                if(direct!=null && scale!=1)
                {
                    originalCurve=Curve(direct);
                    if(scaledCurve==null || curveScale!=scale)
                    {
                        var keys=originalCurve.keys;
                        for(int i=0;i<keys.Length;i++){keys[i].value*=scale;keys[i].inTangent*=scale;keys[i].outTangent*=scale;}
                        scaledCurve=new AnimationCurve(keys){preWrapMode=originalCurve.preWrapMode,postWrapMode=originalCurve.postWrapMode};
                        curveScale=scale;
                    }
                    Curve(direct)=scaledCurve;
                }
                Link(supply)=proxyAmount;Link(consumption)=proxyUsed;redirected=true;
                return true;
            }
            internal void End(bool success)
            {
                if(!redirected)return;
                Link(supply)=originalAmount;Link(consumption)=originalUsed;
                if(direct!=null && scale!=1)Curve(direct)=originalCurve;
                redirected=false;
                if(!success)return;
                var used=Math.Min(proxyUsed.Value,proxyAmount.Value)/ratio;
                if(used>0)
                {
                    if(tank!=null)tank.Consume(used);else consumption.Value=used;
                }
                if(output!=null && engineOn.Value>0 && proxyAmount.Value>0 && output.Value>0)
                { output.Value*=scale;previousScale=scale; }
            }
        }
        [HarmonyPatch]
        internal static class Diesel
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                foreach(var t in new[]{typeof(DieselEngineDirect),typeof(DieselEngineDirectDrive),typeof(DieselEnginePowerSource)})
                    yield return AccessTools.DeclaredMethod(t,"Tick");
            }
            static void Prefix(SimComponent __instance,float __0,out Drive __state)
            {
                __state=null;
                if(!Diesels.TryGetValue(__instance,out var d))return;
                try{ if(d.Begin(__0))__state=d; }
                catch(Exception e){d.End(false);Main.WarnOnce(e.ToString());}
            }
            static void Finalizer(Drive __state,Exception __exception) { __state?.End(__exception==null); }
        }
    }
}
