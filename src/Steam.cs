using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using DV.Simulation.Cars;
using LocoSim.Implementations;

namespace BetterFuelsApi
{
    public static partial class Api
    {
        internal static readonly Dictionary<string,BurnerSpec> Burners=new Dictionary<string,BurnerSpec>();
        public static void RegisterBurner(BurnerSpec b)
        {
            b.Check();
            Main.Steam();
            foreach(var livery in b.Liveries) Burners.Add(livery,b);
        }
        public static SteamBurner GetBurner(TrainCar car)
        {
            if (car && SteamBurner.PerCar.TryGetValue(car,out var burner)) return burner;
            return null;
        }
    }

    public sealed class SteamBurner
    {
        internal static readonly ConditionalWeakTable<TrainCar,SteamBurner> PerCar=new ConditionalWeakTable<TrainCar,SteamBurner>();
        internal static readonly ConditionalWeakTable<Firebox,SteamBurner> PerBox=new ConditionalWeakTable<Firebox,SteamBurner>();
        readonly Burner burner=new Burner();
        readonly TrainCar car;
        readonly BurnerSpec spec;
        readonly Port demand;
        bool ignition;
        public float Demand {get;set;}
        public string SelectedFuel {get;set;}
        public string ActiveFuel {get;private set;}
        public BurnResult Last {get;private set;}
        public bool Enabled {get;private set;}
        public void Ignite(){ Enabled=true; ignition=true; }
        public void Stop(){ Enabled=false; ignition=false; burner.Extinguish(); Last=default; ActiveFuel=null; }
        internal SteamBurner(TrainCar c,BurnerSpec b,Port port)
        { car=c; spec=b; demand=port; Demand=b.DefaultDemand; }
        internal void Tick(Firebox box,float dt)
        {
            if (!Enabled || dt<=0) return;
            if (!car || box.intakeWaterContent.Value>0.5f || box.boilerBrokenState.Value>0)
            { Stop(); return; }
            Tank tank=null;
            foreach(var id in spec.Priority)
            {
                if (SelectedFuel!=null && id!=SelectedFuel) continue;
                var t=Api.GetTank(car,id);
                if(t!=null && t.Fuel.Combustible && t.Amount>0){ tank=t; break; }
            }
            float throttle=Math.Max(0,Math.Min(1,demand?.Value??Demand));
            float temperature=box.temperatureReadOut.Value;
            if (ignition) temperature=Math.Max(temperature,spec.PilotC);
            ignition=false;
            float air=spec.ForcedAirKgPerSecond+Math.Max(0,box.airFlow.Value)*(1-Math.Max(0,box.intakeWaterContent.Value));
            Last=burner.Step(tank,dt,temperature,air,spec.FeedPerSecond,spec.MaxKW*throttle,spec.Efficiency);
            if (!Last.Burning) { Stop(); return; }
            ActiveFuel=tank.Fuel.Id;
            // Firebox.Tick has just reset heat to the coal contribution. DV's boiler reads watts.
            box.heatReadOut.Value+=1000*Last.PowerKW;
            float flame=tank.Fuel.SustainC+(spec.FlameC-tank.Fuel.SustainC)*Math.Min(1,Last.PowerKW/spec.MaxKW);
            box.temperatureReadOut.Value=Math.Max(box.temperatureReadOut.Value,flame);
        }
        [HarmonyPatch(typeof(SimController),"Initialize")]
        internal static class Install
        {
            static void Postfix(SimController __instance,TrainCar trainCar)
            {
                if (!trainCar || !trainCar.carLivery || !Api.Burners.TryGetValue(trainCar.carLivery.id,out var spec)) return;
                var flow=__instance.simFlow;
                var box=flow.OrderedSimComps.OfType<Firebox>().FirstOrDefault(x=>spec.FireboxId==null||x.id==spec.FireboxId);
                Port port=null;
                if (box==null || (spec.DemandPort!=null && !flow.TryGetPort(spec.DemandPort,out port)))
                { Main.WarnOnce("Burner missing firebox or demand port on "+trainCar.carLivery.id); return; }
                var b=new SteamBurner(trainCar,spec,port);
                PerCar.Remove(trainCar); PerCar.Add(trainCar,b);
                PerBox.Remove(box); PerBox.Add(box,b);
            }
        }
        [HarmonyPatch(typeof(Firebox),"Tick")]
        internal static class Fire
        {
            static void Prefix(Firebox __instance,out SteamBurner __state)
            {
                if (!PerBox.TryGetValue(__instance,out __state)) return;
                if (__instance.extinguishExtIn.Value>=1) __state.Stop();
                else if (__instance.ignitionExtIn.Value>=1) __state.Ignite();
            }
            static void Postfix(Firebox __instance,float delta,SteamBurner __state)
            {
                if (__state==null) return;
                try { __state.Tick(__instance,delta); }
                catch(Exception ex){ __state.Stop(); Main.WarnOnce(ex.ToString()); }
            }
        }
    }
}
