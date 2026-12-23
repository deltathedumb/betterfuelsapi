using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using DV;
using DV.CabControls.Spec;
using DV.CabControls;
using DV.ThingTypes;
using UnityEngine;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    public sealed partial class SharedTerminal
    {
        // Pending additions on the same vehicle and physical container are mutually exclusive.
        internal static bool Conflict(LocoResourceModule m,PitStopStation station,int index)
        {
            if(index<0 || !station || !station.locoResourceModules || Binding.Modules.TryGetValue(m,out _))return false;
            var self=Api.GetSharedTerminal(m);
            var group=self?.SelectedCircuit;
            foreach(var other in station.locoResourceModules.resourceModules)
            {
                if(!other || ReferenceEquals(other,m) || other.resourceType!=m.resourceType || Binding.Modules.TryGetValue(other,out _))continue;
                var t=Api.GetSharedTerminal(other);
                if(t?.SelectedCircuit!=group)continue;
                var rows=Rows(other);
                if(index<rows.Count && rows[index].unitsToBuy>0)return true;
            }
            return false;
        }
        // Yard grades are sold under the same price, capacity and car checks a fixed cabinet used.
        internal bool CheckDedicatedOrder()
        {
            if(!Guarded)return true;
            if(!WithinStock())return false;
            var rows=Rows(Module);
            var pit=Station.pitstop;
            var cars=CarsAtPit(pit);
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                if(row.unitsToBuy==0)continue;
                if(i>=cars.Count || !row.car || !ReferenceEquals(cars[i],row.car) || row.car.preventService ||
                    !Rules.Positive(row.unitsToBuy) || !Rules.NonNegative(row.TotalPrice) ||
                    row.pricePerUnit!=Quote(BasePrice,Api.GetFuel(SelectedId)) || Conflict(Module,Station,i))return false;
                if(SelectedCircuit!=null)continue; // Checked in PrepareFluidOrder.
                var p=pit.GetCarParameters(i);
                if(!p || !p.GetCarPitStopParameters().TryGetValue(Module.resourceType,out var level)
                    || row.unitsToBuy>level.maxValue-level.value)return false;
            }
            return true;
        }
    }

    // 0.3.0: grades assigned to a yard share the original terminal and hose. A selector knob beside the terminal's
    // lever, made by Service Terminal API, steps through the standard resource and the grades offered at that yard.
    internal static class Knobs
    {
        static readonly ConditionalWeakTable<LocoResourceModule,object> Done=new ConditionalWeakTable<LocoResourceModule,object>();

        // Yard grades a terminal of this group offers at this yard, in knob order after the standard resource.
        internal static IEnumerable<FuelType> Plan(string group,string yard) =>
            Api.GetFuelGroup(group).Where(f=>f.OfferedAt(yard)).OrderBy(f=>f.Id,StringComparer.Ordinal);
        internal static void Tick()
        {
            if(!PlayerManager.PlayerTransform)return;
            foreach(var t in Api.SharedTerminals)
            {
                var m=t.Module;
                if(!m.isActiveAndEnabled || !t.Station || !t.Station.pitstop)continue;
                // Done once per terminal. One that already has a knob got it from its own mod, with choices of its own.
                if(Done.TryGetValue(m,out _) || ServiceTerminalApi.Api.GetKnob(m)!=null || !t.Choices.Skip(1).Any(id=>Api.GetFuel(id)?.Dedicated==true))continue;
                Done.Add(m,null);
                try
                {
                    ServiceTerminalApi.Api.AddKnob(m,t.Station.pitstop,by=>Step(m,by));
                    Main.Log("Added "+(t.Choices.Count()-1)+"-grade selector at "+t.Yard+" "+m.name);
                }
                catch(Exception e){ Main.WarnOnce("Selector knob at "+t.Yard+" "+m.name+": "+e.Message); }
            }
        }

        static void Step(LocoResourceModule m,int dir)
        {
            var t=Api.GetSharedTerminal(m);
            if(t==null)return;
            var list=t.Choices.ToList();
            int n=list.Count;
            if(n<2)return;
            int at=Math.Max(0,list.IndexOf(t.SelectedId));
            string reason=null;
            // Skip grades this vehicle or player cannot take, so every notch lands on something usable.
            for(int i=1;i<n;i++)
                if(t.TrySelect(list[((at+dir*i)%n+n)%n],out reason))return;
            ServiceTerminalApi.Api.GetKnob(m)?.Refuse(reason??"Nothing else to select");
            Main.Log("Selector at "+t.Yard+" "+m.name+" did not change: "+(reason??"no other choice")+" (choices: "+string.Join(", ",list)+")");
        }

        [HarmonyPatch(typeof(LocoResourceModule),"SetUnitsToBuy")]
        internal static class OrderGuard
        {
            static bool Prefix(LocoResourceModule __instance,ref float __0,PitStopStation ___pitStopStation)
            {
                if(__0<=0 || !___pitStopStation || __0<=__instance.UnitsToBuy)return true;
                var t=Api.GetSharedTerminal(__instance);
                if(t==null)return true;
                int row=___pitStopStation.pitstop.SelectedIndex;
                if((t.Guarded && Api.MissingLicense(t.SelectedId)!=null) || SharedTerminal.Conflict(__instance,___pitStopStation,row))return false;
                // A limited grade cannot be ordered beyond what the yard has on hand.
                var stock=t.Stock;
                if(stock.HasValue)
                {
                    var room=stock.Value-t.Ordered(row);
                    if(__0>room)__0=room;
                    if(__0<=__instance.UnitsToBuy)return false;
                }
                return true;
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateStatusText")]
        internal static class Screen
        {
            static void Postfix(LocoResourceModule __instance)
            {
                var t=Api.GetSharedTerminal(__instance);
                if(t==null || !t.Station)return;
                if(!t.Station.pitstop.IsOccupied)return;
                if(t.Guarded && Api.MissingLicense(t.SelectedId) is string license)__instance.statusText.text=Api.Needs(license).ToUpperInvariant();
                else if(SharedTerminal.Incompatible.Is(__instance))return;
                else if(t.Stock is float stock && stock<1 && t.Ordered(-1)<=0)__instance.statusText.text="OUT OF STOCK";
                else if(SharedTerminal.Conflict(__instance,t.Station,t.Station.pitstop.SelectedIndex))__instance.statusText.text="OTHER ORDER";
            }
        }
    }
}
