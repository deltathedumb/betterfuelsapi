using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DV.CashRegister;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BetterFuelsApi
{
    // Only newly constructed stops receive a binding. The stock resource ID is local to the
    // cloned hardware and is never inserted into a vehicle's native resource dictionary.
    internal sealed class Binding
    {
        internal static readonly ConditionalWeakTable<LocoResourceModule,Binding> Modules=new ConditionalWeakTable<LocoResourceModule,Binding>();
        internal static readonly ConditionalWeakTable<PitStopStation,Binding> Stations=new ConditionalWeakTable<PitStopStation,Binding>();
        // A register can serve several custom terminals: a custom stop's own, or new-group cabinets beside native ones.
        internal static readonly ConditionalWeakTable<CashRegisterWithModules,List<Binding>> Registers=new ConditionalWeakTable<CashRegisterWithModules,List<Binding>>();
        readonly StopContext c;
        readonly Stop s;
        internal readonly FuelType initial;
        internal FuelType fuel;
        internal string SelectedId => fuel?.Id??s.Fuel;
        readonly LocoParameterData view=new LocoParameterData(0,0);
        readonly LocoResourceModule m;
        string blocked;
        readonly Dictionary<CarPitStopParametersBase, CashRegisterModule.CashRegisterModuleData> approved=
            new Dictionary<CarPitStopParametersBase, CashRegisterModule.CashRegisterModuleData>();
        internal Binding(StopContext ctx,bool cabinet=false)
        {
            c=ctx; s=c.Definition; m=c.Terminal; initial=fuel=Api.GetFuel(s.Fuel);
            Modules.Add(m,this);
            if(!cabinet)Stations.Add(c.Station,this);
            var list=Registers.GetValue(c.Register,_=>new List<Binding>());
            list.RemoveAll(x=>!x.m);
            list.Add(this);
        }
        internal bool CanDrain(TrainCar car)=>Lock()==null && Interlock(car)==null;
        string Lock()
        {
            var key=Api.MissingLicense(SelectedId)??s.Licenses.Missing(Api.HasLicense);
            return key==null?null:"Requires "+key.Substring(key.IndexOf(':')+1);
        }
        string Interlock(TrainCar car)
        {
            try {return c.Interlock?.Invoke(car);}
            catch(Exception e) { Main.WarnOnce(e.ToString());return "Equipment fault"; }
        }
        void Display()
        {
            if(fuel!=null)
            {
                var text=fuel.Label()+" ("+fuel.Unit+")";
                m.resourceTypeText.text=text;
                m.Data.resourceName=text;
            }
            var data=m.Data;
            if(fuel==null && string.IsNullOrEmpty(data.resourceName)) data.resourceName=m.resourceTypeText.text;
            if (!data.resourceIcon && m.resourceType.ToV2()!=null) data.resourceIcon=m.resourceType.ToV2().resourceIcon;
            data.car=c.Selected;
        }
        void View(ref LocoParameterData value)
        {
            var car=c.Selected;
            blocked=Lock();
            if (blocked==null && car) blocked=Interlock(car);
            if (!car || blocked!=null) { value=null;return; }
            if (fuel==null) return;
            var t=Api.GetTank(car,SelectedId);
            if (t==null) { value=null;return; }
            view.value=t.Amount; view.maxValue=t.Capacity; value=view;
        }
        bool Checkout(List<CashRegisterModule.CashRegisterModuleData> rows)
        {
            approved.Clear();
            if (m.GetTotalUnitsInBasket()==0) return true;
            var pit=c.Station.pitstop;
            if (!pit.IsOccupied || Lock()!=null || !Api.HasLicense("general:ManualService")) return false;
            var seen=new HashSet<TrainCar>();
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                if (row.unitsToBuy==0) continue;
                var car=row.car;
                if(!car || car.preventService || !seen.Add(car) || i>=pit.EligibleCarsCount
                    || pit.GetCarParameters(i)!=car.GetComponent<CarPitStopParametersBase>()
                    || !Rules.Positive(row.unitsToBuy) || !Rules.NonNegative(row.pricePerUnit)
                    || !Rules.NonNegative(row.TotalPrice) || Interlock(car)!=null) return false;
                if(fuel!=null)
                {
                    if(!Rules.Positive(row.pricePerUnit) || Api.GetTank(car,SelectedId)?.CanAccept(row.unitsToBuy)!=true) return false;
                    approved.Add(pit.GetCarParameters(i),row);
                }
                else
                {
                    var values=pit.GetCarParameters(i).GetCarPitStopParameters();
                    if (!values.TryGetValue(m.resourceType,out var v)||row.unitsToBuy>v.maxValue-v.value) return false;
                }
            }
            return seen.Count>0;
        }

        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourceModule")]
        internal static class Refresh
        {
            static void Prefix(LocoResourceModule __instance,ref LocoParameterData __0)
            {
                if (Modules.TryGetValue(__instance,out var b)) b.View(ref __0);
            }
            static void Postfix(LocoResourceModule __instance,ref float ___flowRate)
            {
                if (!Modules.TryGetValue(__instance,out var b)) return;
                if(b.s.Rate>0) ___flowRate=b.s.Rate;
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourcePricePerUnit")]
        internal static class Price
        {
            static void Prefix(LocoResourceModule __instance,ref float __1)
            {
                if(Modules.TryGetValue(__instance,out var b))
                    __1=(b.s.Price??(b.fuel!=null?b.fuel.Quote(__1):__1))*b.s.PriceMultiplier;
            }
            static void Postfix(LocoResourceModule __instance)
            { if(Modules.TryGetValue(__instance,out var b)) b.Display(); }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateStatusText")]
        internal static class Status
        {
            static void Postfix(LocoResourceModule __instance)
            {
                if (Modules.TryGetValue(__instance,out var b)&&b.blocked!=null)
                {
                    __instance.statusText.color=__instance.colHardError;
                    __instance.statusText.text=b.blocked;
                }
            }
        }
        static readonly AccessTools.FieldRef<LocoResourceModule,List<CashRegisterModule.CashRegisterModuleData>> Rows=
            AccessTools.FieldRefAccess<LocoResourceModule,List<CashRegisterModule.CashRegisterModuleData>>("resourceData");

        [HarmonyPatch(typeof(CashRegisterWithModules),"Buy")]
        internal static class Buy
        {
            static bool Prefix(CashRegisterWithModules __instance,ref bool __result)
            {
                if(!Registers.TryGetValue(__instance,out var list))return true;
                foreach(var b in list.ToArray())
                {
                    if(!b.m || Draining.Has(b.m))continue;
                    bool ok=false;
                    try { ok=b.Checkout(Rows(b.m)); }
                    catch(Exception ex){ Main.WarnOnce(ex.ToString()); }
                    if(ok)continue;
                    foreach(var x in list)x.approved.Clear();
                    __result=false;
                    __instance.Cancel();
                    Main.WarnOnce("Basket cancelled before payment at "+b.s.Id+". Check license, selection and capacity.");
                    return false;
                }
                return true;
            }
            static void Finalizer(CashRegisterWithModules __instance)
            {
                if(Registers.TryGetValue(__instance,out var list)) foreach(var b in list)b.approved.Clear();
            }
        }
        // The module whose paid basket is being delivered. Several terminals of one resource type can share a
        // station, so the delivery belongs to the module that raised it, not to the station.
        [ThreadStatic] static bool delivering;
        [ThreadStatic] static Binding current;
        [HarmonyPatch(typeof(LocoResourceModule),"GetBoughtResource")]
        internal static class Bought
        {
            static void Prefix(LocoResourceModule __instance,out (bool,Binding) __state)
            {
                __state=(delivering,current);
                delivering=true;
                Modules.TryGetValue(__instance,out current);
            }
            static void Finalizer((bool,Binding) __state){ (delivering,current)=__state; }
        }
        // Called by the original GetBoughtResource, after DV has charged and printed a receipt.
        [HarmonyPatch(typeof(PitStopStation),"UpdateParameter")]
        internal static class Deliver
        {
            static bool Prefix(PitStopStation __instance,CarPitStopParametersBase __0,ResourceType __1,float __2)
            {
                Binding b;
                if(delivering)b=current;
                else Stations.TryGetValue(__instance,out b);
                if (b==null || b.fuel==null || __1!=b.m.resourceType) return true;
                if(!b.approved.TryGetValue(__0,out var row) || row.unitsToBuy!=__2) return false;
                b.approved.Remove(__0);
                var car=row.car;
                var tank=Api.GetTank(car,b.SelectedId);
                if(tank==null || !tank.CanAccept(__2)) { Main.WarnOnce("Invalid delivery to "+b.s.Id); return false; }
                tank.Deliver(__2);
                Api.Notify(b.c,car,__2);
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(CarsSaveManager),"GetCarSaveData")]
    static class WriteTanks
    {
        static void Postfix(TrainCar car,JObject __result)
        { try { Api.Save(car,__result); } catch(Exception ex) { Main.WarnOnce(ex.ToString()); } }
    }
    [HarmonyPatch(typeof(CarsSaveManager),"RestoreCarState")]
    static class ReadTanks
    {
        static void Postfix(TrainCar spawnedCar,JObject carState)
        { try { Api.Restore(spawnedCar,carState); } catch(Exception ex){ Main.WarnOnce(ex.ToString()); } }
    }
    [HarmonyPatch(typeof(TrainCar),"PrepareForDestroy")]
    static class Recycle
    {
        static void Prefix(TrainCar __instance) { Api.Forget(__instance); }
    }
}
