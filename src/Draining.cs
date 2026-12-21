using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DV;
using DV.CashRegister;
using DV.PitStops;
using DV.ThingTypes;
using LocoSim.Implementations;
using LocoSim.Resources;
using HarmonyLib;
using UnityEngine;

namespace BetterFuelsApi
{
    public static partial class Api
    {
        public static bool IsDraining => Draining.Physical;
        public static float PendingDrain(LocoResourceModule module)=>Draining.Get(module)?.Quantity??0;
        public static void EnableDraining()=>Main.EnableDraining();
    }

    internal static class Draining
    {
        [ThreadStatic] internal static bool Physical;
        internal sealed class Request
        {
            internal PitStopStation Station;
            internal TrainCar Car;
            internal int Index;
            internal CashRegisterModule.CashRegisterModuleData Row;
            internal float Seconds,Quantity,UnitPrice;
            internal string Name;
            internal bool Approved,Armed;
            internal FluidReservoir Fluid;
            internal Tank Custom;
            internal List<ResourceContainer> Containers;
            internal ResourceType Type;
            internal float Available()
            {
                if(Fluid!=null)return Fluid.Amount;
                if(Custom!=null)return Custom.Amount;
                float amount=0;
                foreach(var c in Containers)if(c.resourceType.ConvertToDVResource()==Type)amount+=c.amountReadOut.Value;
                return amount;
            }
            internal void Apply()
            {
                if(Fluid!=null){Fluid.Consume(Quantity);return;}
                if(Custom!=null){Custom.Consume(Quantity);return;}
                RemovePhysical(Containers,c=>c.resourceType.ConvertToDVResource()==Type,Quantity);
            }
        }
        // Withdraw physical units from native containers with IsDraining set, so grade-aware
        // consumption patches skip their energy or service-life conversion. Returns units removed.
        internal static float RemovePhysical(IEnumerable<ResourceContainer> containers,Func<ResourceContainer,bool> match,float quantity)
        {
            if(containers==null || !Rules.Positive(quantity))return 0;
            float left=quantity;
            bool prior=Physical;
            try
            {
                Physical=true;
                foreach(var c in containers)
                {
                    if(c==null || !match(c))continue;
                    var n=Math.Min(left,c.amountReadOut.Value);
                    if(n>0)c.consumeExtIn.ExternalValueUpdate(n);
                    left-=n;
                    if(left<=0)break;
                }
            }
            finally{Physical=prior;}
            return quantity-Math.Max(0,left);
        }
        static readonly ConditionalWeakTable<LocoResourceModule,Request> Pending=new ConditionalWeakTable<LocoResourceModule,Request>();
        static readonly AccessTools.FieldRef<SimulatedCarPitStopParameters,List<ResourceContainer>> Tanks=
            AccessTools.FieldRefAccess<SimulatedCarPitStopParameters,List<ResourceContainer>>("resourceContainers");
        static readonly AccessTools.FieldRef<CashRegisterModule,Action> Changed=
            AccessTools.FieldRefAccess<CashRegisterModule,Action>("OnUnitsToBuyChanged");
        internal static Request Get(LocoResourceModule m)=>!ReferenceEquals(m,null) && Pending.TryGetValue(m,out var r)?r:null;
        internal static bool Has(LocoResourceModule m)=>Get(m)?.Quantity>0;
        internal static bool CanDrain(ResourceType type)=>(type==ResourceType.Fuel || type==ResourceType.Coal ||
            type==ResourceType.Oil || type==ResourceType.ElectricCharge) && Api.FuelGroups.FirstOrDefault(g=>g.Slot==type)?.Drainable!=false;
        static void Clear(LocoResourceModule m)
        {
            var r=Get(m);
            if(r==null)return;
            Pending.Remove(m);
            if(r.Quantity<=0)return;
            r.Row.unitsToBuy=0;r.Row.pricePerUnit=r.UnitPrice;r.Row.resourceName=r.Name;
            if(m.pricePerUnitText)m.pricePerUnitText.text="$"+r.UnitPrice.ToString("N2");
        }
        static bool Same(LocoResourceModule m,Request r)
        {
            var pit=r.Station.pitstop;
            return pit.IsOccupied && r.Index==pit.SelectedIndex && r.Car && !r.Car.preventService &&
                ReferenceEquals(r.Car,pit.SelectedCar) && ReferenceEquals(r.Row,m.Data);
        }
        internal static bool Arm(LocoResourceModule m,PitStopStation station)
        {
            if(!station || !station.pitstop || !station.pitstop.IsOccupied || !m.IsReady || m.GetTotalUnitsInBasket()!=0)return false;
            var pit=station.pitstop;
            var car=pit.SelectedCar;
            if(!car || car.preventService || !Api.HasLicense("general:ManualService") ||
                SharedTerminal.Conflict(m,station,pit.SelectedIndex))return false;
            var t=Api.GetSharedTerminal(m);
            if(t?.Guarded==true && Api.MissingLicense(t.SelectedId)!=null)return false;
            var r=new Request{Car=car,Index=pit.SelectedIndex,Station=station,Type=m.resourceType,Row=m.Data,Armed=true};
            if(Binding.Modules.TryGetValue(m,out var binding) && binding.fuel!=null)
            {
                if(!binding.CanDrain(car))return false;
                r.Custom=Api.GetTank(car,binding.fuel.Id);
                if(r.Custom==null)return false;
            }
            else if(t?.SelectedCircuit!=null)
            {
                r.Fluid=Api.GetFluidReservoir(car,t.SelectedCircuit);
                if(r.Fluid==null)return false;
            }
            else
            {
                if(!CanDrain(m.resourceType) || !(pit.SelectedCarParams is SimulatedCarPitStopParameters p))return false;
                r.Containers=Tanks(p);
                if(r.Containers==null)return false;
            }
            if(r.Available()<=0)return false;
            r.Name=r.Row.resourceName;r.UnitPrice=r.Row.pricePerUnit;
            Pending.Add(m,r);
            return true;
        }
        [HarmonyPatch(typeof(LocoResourceModule),"OnValvePositionChange")]
        internal static class Lever
        {
            static void Prefix(LocoResourceModule __instance,int __0,int ___flowMultiplier,PitStopStation ___pitStopStation)
            {
                var r=Get(__instance);
                if(__0==0)
                {
                    if(r!=null && r.Quantity<=0)Clear(__instance);
                    else if(r!=null)r.Armed=false;
                    return;
                }
                if(__0!=1 || ___flowMultiplier!=0)return;
                if(r!=null)r.Armed=true;
                else Arm(__instance,___pitStopStation);
            }
        }
        internal static void Preview(LocoResourceModule m, Request r,float seconds,float rate)
        {
            if(!r.Armed || !Same(m,r) || !m.IsReady || SharedTerminal.Conflict(m,r.Station,r.Index))
            {r.Armed=false;return;}
            r.Seconds+=seconds;
            if(r.Seconds<2f)return;
            float next=Math.Min(r.Available(),r.Quantity+rate*seconds);
            if(next==r.Quantity || !Rules.Positive(next))return;
            r.Quantity=next;
            r.Row.unitsToBuy=next;r.Row.pricePerUnit=0;r.Row.resourceName="DRAIN "+r.Name;
            Changed(m)?.Invoke();
        }
        [HarmonyPatch(typeof(LocoResourceModule),"Update")]
        internal static class Flow
        {
            static void Postfix(LocoResourceModule __instance,int ___flowMultiplier,float ___flowRate)
            {
                var m=__instance;
                var r=Get(m);
                if(r==null || !TimeUtil.IsFlowing)return;
                if(!Same(m,r)){Clear(m);Changed(m)?.Invoke();return;}
                if(___flowMultiplier<0 && r.Armed)Preview(m,r,Time.deltaTime,___flowRate);
                Display(m,r);
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourceModule")]
        internal static class DisplayAfterRefresh
        {
            static void Postfix(LocoResourceModule __instance)
            {
                var r=Get(__instance);
                if(r!=null && Same(__instance,r))Display(__instance,r);
            }
        }
        static void Display(LocoResourceModule m,Request r)
        {
                if(r.Quantity<=0)
                {
                    if(r.Armed)m.statusText.text=r.Seconds<2?"DRAIN? "+Math.Ceiling(2-r.Seconds).ToString("0")+"s":"EMPTY";
                    return;
                }
                m.statusText.text="DRAIN $0";
                m.differenceValueText.text="-"+r.Quantity.ToString("N2");
                m.pricePerUnitText.text="$0.00";
                m.totalPriceText.text="$0.00";
                // Keep CURRENT and the actual gauge on the physical level until checkout.
                m.currentValueText.text=r.Available().ToString("N2");
                m.indicator.UpdateIndicator(0,m.AbsoluteMaxValue,r.Available(),0);
        }
        [HarmonyPatch(typeof(LocoResourceModule),"SetUnitsToBuy")]
        internal static class Freeze
        {
            static bool Prefix(LocoResourceModule __instance)=>!Has(__instance);
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourcePricePerUnit")]
        internal static class Price
        {
            [HarmonyPriority(Priority.Last)]
            static void Postfix(LocoResourceModule __instance)
            {
                var r=Get(__instance);
                if(r==null || r.Quantity<=0)return;
                if(!Same(__instance,r)){Clear(__instance);Changed(__instance)?.Invoke();return;}
                r.Row.pricePerUnit=0;r.Row.resourceName="DRAIN "+r.Name;
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"ResetData")]
        internal static class Reset {static void Prefix(LocoResourceModule __instance)=>Clear(__instance);}
        [HarmonyPatch(typeof(LocoResourceModule),"ConnectTo")]
        internal static class Disconnect {static void Prefix(LocoResourceModule __instance)=>Clear(__instance);}

        [HarmonyPatch(typeof(CashRegisterWithModules),"Buy")]
        internal static class Checkout
        {
            [HarmonyPriority(Priority.First)]
            static bool Prefix(CashRegisterWithModules __instance,ref bool __result)
            {
                foreach(var part in __instance.registerModules)
                {
                    if(!(part is LocoResourceModule m) || !Has(m))continue;
                    var r=Get(m);
                    if(!Same(m,r) || !m.IsReady || !Api.HasLicense("general:ManualService") ||
                       (Api.GetSharedTerminal(m) is SharedTerminal selected && selected.Guarded && Api.MissingLicense(selected.SelectedId)!=null) ||
                       r.Row.pricePerUnit!=0 || r.Row.unitsToBuy!=r.Quantity || r.Quantity>r.Available() ||
                       m.GetTotalUnitsInBasket()!=r.Quantity || SharedTerminal.Conflict(m,r.Station,r.Index) ||
                       (Binding.Modules.TryGetValue(m,out var b) && !b.CanDrain(r.Car)))
                    {
                        __result=false;
                        __instance.Cancel();
                        return false;
                    }
                    r.Approved=true;
                }
                return true;
            }
            static void Finalizer(CashRegisterWithModules __instance)
            {
                foreach(var part in __instance.registerModules)
                    if(part is LocoResourceModule m && Get(m) is Request r)r.Approved=false;
            }
        }
        // DV calls GetBoughtResource only after successful payment and receipt generation.
        [HarmonyPatch(typeof(LocoResourceModule),"GetBoughtResource")]
        internal static class Commit
        {
            static bool Prefix(LocoResourceModule __instance)
            {
                var r=Get(__instance);
                if(r==null || r.Quantity<=0)return true;
                if(!r.Approved)return false;
                r.Approved=false;
                Clear(__instance);
                r.Apply();
                return false;
            }
        }
    }
}
