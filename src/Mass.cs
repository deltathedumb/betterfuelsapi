using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System.Runtime.CompilerServices;
using DV.Simulation.Cars;
using HarmonyLib;

namespace BetterFuelsApi
{
    public static partial class Api
    {
        static readonly ConditionalWeakTable<ResourceContainerController,TrainCar> Owners=new ConditionalWeakTable<ResourceContainerController,TrainCar>();
        [HarmonyPatch(typeof(TrainMassController),"SetResourceContainerController")]
        internal static class LinkCar
        {
            static void Postfix(ResourceContainerController __0,TrainCar ___car)
            {
                if(__0==null || !___car)return;
                Owners.Remove(__0); Owners.Add(__0,___car);
            }
        }
        [HarmonyPatch(typeof(ResourceContainerController),"GetResourcesMass")]
        internal static class AddMass
        {
            static void Postfix(ResourceContainerController __instance,ref float __result)
            {
                if(!Owners.TryGetValue(__instance,out var car) || !car || !car.carLivery)return;
                if(Specs.TryGetValue(car.carLivery.id,out var specs))
                    foreach(var id in specs.Keys) GetTank(car,id);
                if(Cars.TryGetValue(car,out var state))
                    foreach(var tank in state.Active.Values) __result+=tank.MassKg;
            }
        }
    }
}
