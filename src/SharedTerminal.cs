using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using DV.CashRegister;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;

namespace BetterFuelsApi
{
    public static partial class Api
    {
        public static IEnumerable<Fuel> GetFuelGroup(string group) =>
            Fuels.Values.Where(f=>group!=null && f.Group==group);
        public static SharedTerminal GetSharedTerminal(LocoResourceModule m) =>
            !ReferenceEquals(m,null) && SharedTerminal.Index.TryGetValue(m,out var value)?value:null;
        public static IEnumerable<SharedTerminal> SharedTerminals => SharedTerminal.Snapshot();
        public static SharedTerminal CurrentDelivery => SharedTerminal.InProgress;
    }

    // One selection per physical module, shared by its entire basket.
    public sealed class SharedTerminal
    {
        internal static readonly ConditionalWeakTable<LocoResourceModule,SharedTerminal> Index=new ConditionalWeakTable<LocoResourceModule,SharedTerminal>();
        static readonly List<WeakReference<SharedTerminal>> live=new List<WeakReference<SharedTerminal>>();
        [ThreadStatic] internal static SharedTerminal InProgress;
        readonly Binding custom;
        string originalLabel;
        public LocoResourceModule Module {get;}
        public PitStopStation Station {get;}
        public string Group {get;}
        public bool Native => custom==null;
        public string DefaultId {get;}
        public string SelectedId {get;private set;}
        public float BasePrice {get;private set;}=-1;
        public TrainCar Car => Station.pitstop.IsOccupied?Station.pitstop.SelectedCar:null;
        public bool HasBasket => Module.GetTotalUnitsInBasket()>0;
        public IEnumerable<string> Choices
        {
            get
            {
                yield return DefaultId;
                foreach(var x in Api.GetFuelGroup(Group)) if(x.Id!=DefaultId) yield return x.Id;
            }
        }
        internal SharedTerminal(LocoResourceModule m,PitStopStation s,string group,Binding owner)
        {
            Module=m; Station=s; Group=group; custom=owner;
            DefaultId=SelectedId=owner?.initial.Id??group;
        }
        internal static SharedTerminal[] Snapshot()
        {
            var items=new List<SharedTerminal>();
            for(int i=live.Count-1;i>=0;i--)
            {
                if (!live[i].TryGetTarget(out var t) || !t.Module || !t.Station || Api.GetSharedTerminal(t.Module)!=t)
                    live.RemoveAt(i);
                else if(t.Module.isActiveAndEnabled)items.Add(t);
            }
            return items.ToArray();
        }
        internal static string Reject(string id,string group,string original,bool pending)
        {
            if(pending)return "Pay or cancel the current order first";
            if(id==null || (id!=original && Api.GetFuel(id)?.Group!=group))return "Incompatible fuel group";
            return Api.MissingLicense(id);
        }
        public bool TrySelect(string id,out string reason)
        {
            if(!Module || !Station || Api.GetSharedTerminal(Module)!=this || !Station.pitstop || !Station.pitstop.IsOccupied || !Car || BasePrice<0)
            {reason="No vehicle at this terminal";return false;}
            if(Native && Module.AbsoluteMaxValue<=0){reason="Vehicle has no matching container";return false;}
            reason=Reject(id,Group,DefaultId,HasBasket);
            if(reason!=null)return false;
            if(custom!=null && Api.GetTank(Car,id)==null){reason="No compatible tank";return false;}
            Set(id);
            return true;
        }
        void Set(string id)
        {
            SelectedId=id;
            if(custom!=null)custom.fuel=Api.GetFuel(id);
            if(BasePrice>=0 && Module && Station && Station.pitstop.IsOccupied)
            {
                Module.UpdateResourcePricePerUnit(Car,BasePrice);
                if(custom!=null)Station.DisplayLatestCarParamsReport(false);
            }
        }
        void Reset() => RestoreDefault(true);
        void RestoreDefault(bool connected)
        {
            if(SelectedId==DefaultId)return;
            if(connected)
            {
                Set(DefaultId);
                if(Native && BasePrice>=0 && Module && Station && !Station.pitstop.IsOccupied)
                    Module.UpdateResourcePricePerUnit(null,BasePrice);
            }
            else
            {
                SelectedId=DefaultId;
                if(custom!=null)custom.fuel=custom.initial;
            }
            if(Module && originalLabel!=null)Module.resourceTypeText.text=originalLabel;
        }
        internal static float Quote(float price,Fuel grade) =>
            grade==null || price<=0?price:grade.StockPriceFactor.HasValue?price*grade.StockPriceFactor.Value:grade.Price;

        [HarmonyPatch(typeof(LocoResourceModule),"ConnectTo")]
        internal static class Connect
        {
            static void Postfix(LocoResourceModule __instance,PitStopStation __0)
            {
                if(Index.TryGetValue(__instance,out var previous))
                {
                    if(previous.Station && previous.Station.pitstop)previous.Station.pitstop.CarExited-=previous.Reset;
                    previous.RestoreDefault(false);
                    Index.Remove(__instance);
                }
                if(!__0)return;
                Binding.Modules.TryGetValue(__instance,out var binding);
                string group;
                if(binding!=null)
                {
                    // A custom tank must stay separate from a native resource container.
                    group=binding.initial?.Group;
                    if(group==null)return;
                }
                else
                {
                    group=Rules.Stock.FirstOrDefault(x=>x.Value==__instance.resourceType).Key;
                    if(group==null || !Api.GetFuelGroup(group).Any())return;
                }
                var t=new SharedTerminal(__instance,__0,group,binding);
                Index.Add(__instance,t);
                live.Add(new WeakReference<SharedTerminal>(t));
                __0.pitstop.CarExited+=t.Reset;
            }
        }

        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourcePricePerUnit")]
        internal static class Cost
        {
            [HarmonyPriority(Priority.First)]
            static void Prefix(LocoResourceModule __instance,ref float __1)
            {
                if(!Index.TryGetValue(__instance,out var t))return;
                t.BasePrice=__1;
                if(t.Native) __1=Quote(__1,Api.GetFuel(t.SelectedId));
            }
            static void Postfix(LocoResourceModule __instance)
            {
                if(!Index.TryGetValue(__instance,out var t)||!t.Native)return;
                var m=__instance;
                var f=Api.GetFuel(t.SelectedId);
                if(f==null && t.originalLabel==null)
                {
                    if(t.Station.pitstop.IsOccupied && !string.IsNullOrEmpty(m.resourceTypeText.text))
                        m.Data.resourceName=m.resourceTypeText.text;
                    return;
                }
                if(t.originalLabel==null)t.originalLabel=m.resourceTypeText.text;
                string label=f?.Name??t.originalLabel;
                m.resourceTypeText.text=label;
                m.Data.resourceName=label;
                if(!m.Data.resourceIcon)m.Data.resourceIcon=m.resourceType.ToV2().resourceIcon;
                if(f==null)t.originalLabel=null;
            }
        }

        [HarmonyPatch(typeof(CashRegisterWithModules),"Buy")]
        internal static class Payment
        {
            static bool Prefix(CashRegisterWithModules __instance,ref bool __result)
            {
                foreach(var module in __instance.registerModules)
                {
                    if(!(module is LocoResourceModule m) || !Index.TryGetValue(m,out var t) || !t.Native || t.SelectedId==t.DefaultId || !t.HasBasket)continue;
                    if(!t.Station.pitstop.IsOccupied || Api.MissingLicense(t.SelectedId)!=null || !Api.HasLicense("general:ManualService"))
                    {
                        __result=false;
                        __instance.Cancel();
                        t.Reset();
                        return false;
                    }
                }
                return true;
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"GetBoughtResource")]
        internal static class Delivery
        {
            static void Prefix(LocoResourceModule __instance,out SharedTerminal __state)
            {
                __state=InProgress;
                InProgress=Api.GetSharedTerminal(__instance);
            }
            static void Finalizer(SharedTerminal __state){ InProgress=__state; }
        }
    }
}
