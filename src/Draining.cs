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

    // The game stops a reversed lever once the order is back to nothing. With draining on, it keeps going into the
    // tank: the same movement first takes back what was added, then drains. Forward undoes a drain the same way.
    // The tank changes only when the order is confirmed at the register, for $0.
    internal static class Draining
    {
        [ThreadStatic] internal static bool Physical;
        internal sealed class Request
        {
            internal PitStopStation Station;
            internal TrainCar Car;
            internal int Index;
            internal CashRegisterModule.CashRegisterModuleData Row;
            internal float Quantity,UnitPrice;
            internal string Name;
            internal bool Approved,Moving;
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
        // Start a drain on the selected vehicle. reason is what to show when it can't, or null when the terminal's
        // own status already says why (nothing connected, empty tank).
        internal static bool Arm(LocoResourceModule m,PitStopStation station,out string reason)
        {
            reason=null;
            var t=Api.GetSharedTerminal(m);
            bool custom=Binding.Modules.TryGetValue(m,out var binding) && binding.fuel!=null;
            if(!custom && t?.SelectedCircuit==null && !CanDrain(m.resourceType))return false;   // Water, sand and repairs.
            if(!station || !station.pitstop || !station.pitstop.IsOccupied || !m.IsReady)return false;
            var pit=station.pitstop;
            var car=pit.SelectedCar;
            if(!car || car.preventService || !Api.HasLicense("general:ManualService"))return false;
            if(m.GetTotalUnitsInBasket()!=0 || SharedTerminal.Conflict(m,station,pit.SelectedIndex)){reason="OTHER ORDER";return false;}
            if(t?.Guarded==true && Api.MissingLicense(t.SelectedId)!=null)return false;
            var r=new Request{Car=car,Index=pit.SelectedIndex,Station=station,Type=m.resourceType,Row=m.Data};
            if(custom)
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
                if(!(pit.SelectedCarParams is SimulatedCarPitStopParameters p))return false;
                r.Containers=Tanks(p);
                if(r.Containers==null)return false;
            }
            if(r.Available()<=0)return false;
            r.Name=r.Row.resourceName;r.UnitPrice=r.Row.pricePerUnit;
            Pending.Add(m,r);
            return true;
        }
        // Move a pending drain by some units: more in reverse, less going forward. At zero the order is gone and the
        // game's own filling takes over.
        internal static void Preview(LocoResourceModule m,Request r,float units)
        {
            r.Moving=false;
            if(!Rules.Finite(units) || !Same(m,r) || !m.IsReady || SharedTerminal.Conflict(m,r.Station,r.Index))return;
            float next=Math.Max(0,Math.Min(r.Available(),r.Quantity+units));
            if(next==r.Quantity)return;
            if(next<=0)Clear(m);
            else
            {
                r.Quantity=next; r.Moving=true;
                r.Row.unitsToBuy=next;r.Row.pricePerUnit=0;r.Row.resourceName="DRAIN "+r.Name;
            }
            Changed(m)?.Invoke();
        }
        // The terminal whose lever is reversed with nothing it can drain, and when to look again.
        static LocoResourceModule refused;
        static string refusal;
        static float retry;
        // One frame of the lever. flow is -1 reversed, 1 forward and 0 neutral; units is how much flows this frame.
        // Returns the pending drain, if any, and a message when the lever is reversed but can't drain.
        internal static Request Step(LocoResourceModule m,PitStopStation station,int flow,float units,float now,out string message)
        {
            message=null;
            var r=Get(m);
            if(r!=null && !Same(m,r)){ Clear(m);Changed(m)?.Invoke();r=null; }
            if(r==null)
            {
                // The game takes back a pending fill first, then stops. Carry on from there.
                if(flow>=0 || m.UnitsToBuy>0)return null;
                if(ReferenceEquals(refused,m) && now<retry && retry<=now+1){ message=refusal; return null; }
                if(!Arm(m,station,out refusal)){ refused=m; retry=now+.25f; message=refusal; return null; }
                r=Get(m);
            }
            if(flow!=0)Preview(m,r,-flow*units);
            else { r.Moving=false; if(r.Quantity<=0)Clear(m); }
            return Get(m);
        }
        [HarmonyPatch(typeof(LocoResourceModule),"Update")]
        internal static class Flow
        {
            // The bell rings when an order fills the tank. A drain is not one.
            static void Prefix(LocoResourceModule __instance,ref bool ___limitHit){ if(Has(__instance))___limitHit=true; }
            static void Postfix(LocoResourceModule __instance,int ___flowMultiplier,float ___flowRate,PitStopStation ___pitStopStation)
            {
                if((___flowMultiplier>=0 && Get(__instance)==null) || !TimeUtil.IsFlowing)return;
                var r=Step(__instance,___pitStopStation,___flowMultiplier,___flowRate*Time.deltaTime,Time.time,out var message);
                if(r!=null)Display(__instance,r);
                else if(message!=null)__instance.statusText.text=message;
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
                if(r.Quantity<=0)return;
                m.statusText.text=r.Moving?"DRAINING":"PAY $0 TO DRAIN";
                m.differenceValueText.text="-"+r.Quantity.ToString("N2");
                m.pricePerUnitText.text="$0.00";
                m.totalPriceText.text="$0.00";
                // CURRENT and its needle stay on the physical level until checkout. The other needle shows what will be left.
                float held=r.Available(),full=m.AbsoluteMaxValue;
                m.currentValueText.text=held.ToString("N2");
                IndicatorGauge now=m.indicator.currentIndicator,after=m.indicator.targetIndicator;
                now.minValue=after.minValue=0; now.maxValue=after.maxValue=full;
                after.minAngle=now.minAngle; after.maxAngle=now.maxAngle;
                now.Value=held; after.Value=held-r.Quantity;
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
