using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Runtime.CompilerServices;
using DV.Simulation.Cars;
using HarmonyLib;
using LocoSim.Implementations;
using UnityEngine;

namespace BetterFuelsApi
{
    // Explicit engine effects for one fuel type. Leave a value out to keep the automatic one.
    public sealed class EngineEffect
    {
        public float? Power;        // Maximum engine output. 0.25 to 3.
        public float? Consumption;  // Fuel used for the same running. 0.25 to 4.
        public float? Wear;         // Engine damage while running. 0 to 5.
        public float? Heat;         // Engine heat output. 0.25 to 3.
        public float? Starting;     // Ease of starting. Above 1 starts sooner, below 1 needs more cranking. 0.25 to 4.
        public float? Emissions;    // Pollution charged for burning it, and steam smoke. 0 to 5.
        internal void Check()
        {
            Range(Power,.25f,3,"Power"); Range(Consumption,.25f,4,"Consumption"); Range(Wear,0,5,"Wear");
            Range(Heat,.25f,3,"Heat"); Range(Starting,.25f,4,"Starting"); Range(Emissions,0,5,"Emissions");
        }
        static void Range(float? v,float min,float max,string name)
        {
            if(v.HasValue && !(v>=min && v<=max))throw new ArgumentException("Effects "+name+" must be "+min+" to "+max);
        }
    }

    // Resolved multipliers. 1 is the game's standard fuel.
    public readonly struct EngineEffects
    {
        public readonly float Power, Consumption, Wear, Heat, Starting, Emissions;
        public EngineEffects(float power,float consumption,float wear,float heat,float starting,float emissions)
        { Power=power; Consumption=consumption; Wear=wear; Heat=heat; Starting=starting; Emissions=emissions; }
        public static readonly EngineEffects Standard=new EngineEffects(1,1,1,1,1,1);
        public bool IsStandard => Power==1 && Consumption==1 && Wear==1 && Heat==1 && Starting==1 && Emissions==1;
        // Heat released per unit burned in a firebox, relative to standard.
        public float EnergyPerUnit => Power/Consumption;
        // Effects of a tank where only part is this fuel and the rest is standard.
        public EngineEffects Share(float part)
        {
            part=Mathf.Clamp01(part);
            float L(float v)=>1+(v-1)*part;
            return new EngineEffects(L(Power),L(Consumption),L(Wear),L(Heat),L(Starting),L(Emissions));
        }
        public EngineEffects With(EngineEffect e)=>e==null?this:new EngineEffects(e.Power??Power,e.Consumption??Consumption,
            e.Wear??Wear,e.Heat??Heat,e.Starting??Starting,e.Emissions??Emissions);
        public override string ToString()=>
            $"power {Power:0.##}, consumption {Consumption:0.##}, wear {Wear:0.##}, heat {Heat:0.##}, starting {Starting:0.##}, emissions {Emissions:0.##}";
    }

    public static partial class Api
    {
        // Automatic engine effects for fuels without explicit Effects values. On by default.
        public static void SetAutomaticEngineEffects(bool on){ FuelEffects.Automatic=on; }
        public static bool AutomaticEngineEffects => FuelEffects.Automatic;
        public static EngineEffects GetEngineEffects(FuelType f)=>f==null?EngineEffects.Standard:f.EngineEffects();
        // Effects acting on this vehicle's engine now, from the grade in its tank and that grade's share.
        public static EngineEffects GetEngineEffects(TrainCar car)=>FuelEffects.For(car);
    }

    // Applies fuel effects to the game's own engines: every native diesel (DieselEngineDirect) and firebox.
    internal static class FuelEffects
    {
        internal static bool Automatic=true;
        // Replaceable for offline checks, where Unity's clock is unavailable.
        internal static Func<float> Clock=()=>Time.realtimeSinceStartup;
        sealed class Holder { internal EngineEffects Value=EngineEffects.Standard; internal float Next=-1; }
        static readonly ConditionalWeakTable<TrainCar,Holder> Cache=new ConditionalWeakTable<TrainCar,Holder>();
        static readonly ConditionalWeakTable<SimComponent,TrainCar> Owners=new ConditionalWeakTable<SimComponent,TrainCar>();

        internal static EngineEffects Compute(TrainCar car)
        {
            var (f,part)=EngineSounds.Current(car);
            return f==null || !f.Combustible?EngineEffects.Standard:f.EngineEffects().Share(part);
        }
        // Cached for a second, so engines ticking every frame do not search tanks.
        internal static EngineEffects For(TrainCar car)
        {
            if(!car)return EngineEffects.Standard;
            var h=Cache.GetValue(car,_=>new Holder());
            float now=Clock();
            if(now>=h.Next){ h.Value=Compute(car); h.Next=now+1; }
            return h.Value;
        }
        internal static void Refresh(TrainCar car){ if(car && Cache.TryGetValue(car,out var h))h.Next=-1; }

        [HarmonyPatch(typeof(SimController),"Initialize")]
        internal static class Bind
        {
            static void Postfix(SimController __instance,TrainCar trainCar)
            {
                if(!trainCar || __instance?.simFlow==null)return;
                foreach(var part in __instance.simFlow.OrderedSimComps)
                    if(part is DieselEngineDirect || part is Firebox)Own(part,trainCar);
            }
        }
        internal static void Own(SimComponent part,TrainCar car){ Owners.Remove(part); Owners.Add(part,car); }

        sealed class DieselState
        {
            internal bool Active, StartChanged, CurveChanged;
            internal float Injection, RpmMin, Env;
            internal EngineEffects Effects;
            internal AnimationCurve Original, Scaled;
            internal float CurveScale;
        }
        static readonly ConditionalWeakTable<DieselEngineDirect,DieselState> States=new ConditionalWeakTable<DieselEngineDirect,DieselState>();
        static readonly AccessTools.FieldRef<DieselEngineDirect,float> Injection=AccessTools.FieldRefAccess<DieselEngineDirect,float>("fuelInjection");
        static readonly AccessTools.FieldRef<DieselEngineDirect,float> RpmMin=AccessTools.FieldRefAccess<DieselEngineDirect,float>("engineRpmMin");
        static readonly AccessTools.FieldRef<DieselEngineDirect,bool> On=AccessTools.FieldRefAccess<DieselEngineDirect,bool>("engineOn");
        static readonly AccessTools.FieldRef<DieselEngineDirect,AnimationCurve> Curve=AccessTools.FieldRefAccess<DieselEngineDirect,AnimationCurve>("rpmToPowerCurve");

        static AnimationCurve ScaledCurve(DieselState s,AnimationCurve original,float scale)
        {
            if(s.Scaled!=null && s.Original==original && s.CurveScale==scale)return s.Scaled;
            var keys=original.keys;
            for(int i=0;i<keys.Length;i++){ keys[i].value*=scale; keys[i].inTangent*=scale; keys[i].outTangent*=scale; }
            s.Scaled=new AnimationCurve(keys){preWrapMode=original.preWrapMode,postWrapMode=original.postWrapMode};
            s.Original=original; s.CurveScale=scale;
            return s.Scaled;
        }

        // Fields are changed for this tick only and restored in the finalizer, so saves and other mods see stock values.
        [HarmonyPatch(typeof(DieselEngineDirect),"Tick")]
        internal static class Diesel
        {
            static void Prefix(DieselEngineDirect __instance,out DieselState __state)
            {
                __state=null;
                if(!Owners.TryGetValue(__instance,out var car))return;
                var e=For(car);
                if(e.IsStandard)return;
                var s=States.GetValue(__instance,_=>new DieselState());
                s.Effects=e; s.Env=__instance.fuelEnvDamage.Value; s.Active=true;
                // Engines with an EngineSpec already have power and fuel use set from their own tanks.
                if(!Engines.Handles(__instance))
                {
                    s.Injection=Injection(__instance);
                    Injection(__instance)=s.Injection*e.Consumption;
                    if(e.Power!=1)
                    {
                        var original=Curve(__instance);
                        Curve(__instance)=ScaledCurve(s,original,e.Power);
                        s.Original=original; s.CurveChanged=true;
                    }
                }
                if(!On(__instance) && e.Starting!=1)
                {
                    s.RpmMin=RpmMin(__instance);
                    RpmMin(__instance)=s.RpmMin/e.Starting;
                    s.StartChanged=true;
                }
                __state=s;
            }
            static void Postfix(DieselEngineDirect __instance,DieselState __state)
            {
                if(__state==null)return;
                var e=__state.Effects;
                if(e.Wear!=1)__instance.generatedEngineDamageReadOut.Value*=e.Wear;
                if(e.Heat!=1)__instance.heatOut.Value*=e.Heat;
                if(e.Emissions!=1)
                {
                    float added=__instance.fuelEnvDamage.Value-__state.Env;
                    if(added>0)__instance.fuelEnvDamage.Value=__state.Env+added*e.Emissions;
                }
            }
            static void Finalizer(DieselEngineDirect __instance,DieselState __state)
            {
                if(__state==null || !__state.Active)return;
                if(!Engines.Handles(__instance))Injection(__instance)=__state.Injection;
                if(__state.CurveChanged){ Curve(__instance)=__state.Original; __state.CurveChanged=false; }
                if(__state.StartChanged){ RpmMin(__instance)=__state.RpmMin; __state.StartChanged=false; }
                __state.Active=false;
            }
        }

        // Heat per kg burned follows the coal's energy. Pollution and smoke follow its emissions.
        [HarmonyPatch(typeof(Firebox),"SimulateCombustion")]
        internal static class Fire
        {
            static void Prefix(Firebox __instance,out float __state){ __state=__instance.coalEnvDamage.Value; }
            static void Postfix(Firebox __instance,float __state)
            {
                if(Engines.Handles(__instance) || !Owners.TryGetValue(__instance,out var car))return;
                var e=For(car);
                if(e.IsStandard)return;
                if(e.EnergyPerUnit!=1)__instance.heatReadOut.Value*=e.EnergyPerUnit;
                if(e.Emissions!=1)
                {
                    float added=__instance.coalEnvDamage.Value-__state;
                    if(added>0)__instance.coalEnvDamage.Value=__state+added*e.Emissions;
                    __instance.smokeDensityReadOut.Value=Mathf.Clamp01(__instance.smokeDensityReadOut.Value*e.Emissions);
                }
            }
        }
    }
}
