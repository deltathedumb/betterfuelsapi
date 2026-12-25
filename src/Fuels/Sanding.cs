using FuelType = ServiceAPI.FuelGroup.FuelType;
using System;
using System.Runtime.CompilerServices;
using DV.Simulation.Cars;
using HarmonyLib;
using LocoSim.Implementations;
using UnityEngine;

namespace ServiceAPI
{
    // What a sand grade (Group dv.sand) does under the wheels. Leave a value out for the game's own sand.
    public sealed class SandEffect
    {
        public float? Grip;   // Grip the sander adds. 1 is the game's sand, 0 adds none. 0 to 2.
        public float? Use;    // Sand used at the same sander setting. 0.1 to 4.
        internal void Check()
        {
            Range(Grip,0,2,"Grip"); Range(Use,.1f,4,"Use");
        }
        static void Range(float? v,float min,float max,string name)
        {
            if(v.HasValue && !(v>=min && v<=max))throw new ArgumentException("SandEffect "+name+" must be "+min+" to "+max);
        }
    }

    public static partial class Api
    {
        // The sand grade in this vehicle's sandbox, its share of the contents, and what they do to the sander now.
        // Fuel is null for the game's own sand. Topping up with another sand fades the effect.
        public static (FuelType Fuel,float Part,float Grip,float Use) GetSand(TrainCar car)=>Sanding.For(car);
    }

    // Applies sand grades to the game's own sanders.
    internal static class Sanding
    {
        static readonly ConditionalWeakTable<Sander,TrainCar> Owners=new ConditionalWeakTable<Sander,TrainCar>();
        static readonly AccessTools.FieldRef<Sander,float> Max=AccessTools.FieldRefAccess<Sander,float>("sandCoeficientMax");
        static readonly AccessTools.FieldRef<Sander,float> Rate=AccessTools.FieldRefAccess<Sander,float>("sandConsumptionRate");
        internal static void Own(Sander sander,TrainCar car){ Owners.Remove(sander); Owners.Add(sander,car); }

        internal static (FuelType,float,float,float) For(TrainCar car)
        {
            var (f,part)=EngineSounds.Grade(car,"dv.sand");
            if(f==null)return (null,0,1,1);
            part=Mathf.Clamp01(part);
            float L(float? v)=>1+((v??1)-1)*part;
            return (f,part,L(f.SandEffect?.Grip),L(f.SandEffect?.Use));
        }

        [HarmonyPatch(typeof(SimController),"Initialize")]
        internal static class Bind
        {
            static void Postfix(SimController __instance,TrainCar trainCar)
            {
                if(!trainCar || __instance?.simFlow==null)return;
                foreach(var part in __instance.simFlow.OrderedSimComps)
                    if(part is Sander s)Own(s,trainCar);
            }
        }

        // The sander's two settings are changed for this tick only and restored in the finalizer.
        [HarmonyPatch(typeof(Sander),"Tick")]
        internal static class Flow
        {
            static void Prefix(Sander __instance,out (bool On,float Max,float Rate) __state)
            {
                __state=default;
                if(!Owners.TryGetValue(__instance,out var car))return;
                var (f,_,grip,use)=For(car);
                if(f==null || (grip==1 && use==1))return;
                __state=(true,__instance.sandCoeficientMax,__instance.sandConsumptionRate);
                Max(__instance)=1+(__state.Max-1)*grip;
                Rate(__instance)=__state.Rate*use;
            }
            static void Finalizer(Sander __instance,(bool On,float Max,float Rate) __state)
            {
                if(!__state.On)return;
                Max(__instance)=__state.Max;
                Rate(__instance)=__state.Rate;
            }
        }
    }
}
