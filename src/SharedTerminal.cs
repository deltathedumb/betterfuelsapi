using FuelType = BetterFuelsApi.FuelGroup.FuelType;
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
        public static IEnumerable<FuelType> GetFuelGroup(string group) =>
            Fuels.Values.Where(f=>group!=null && f.Group==group);
        public static SharedTerminal GetSharedTerminal(LocoResourceModule m) =>
            !ReferenceEquals(m,null) && SharedTerminal.Index.TryGetValue(m,out var value)?value:null;
        public static IEnumerable<SharedTerminal> SharedTerminals => SharedTerminal.Snapshot();
        public static SharedTerminal CurrentDelivery => SharedTerminal.InProgress;
        // The grade the debug controls are putting into a native container right now, or null.
        // A mod that tracks grades in native containers reads it the way it reads CurrentDelivery.
        public static FuelType FillingGrade { get; internal set; }
    }

    // One selection per physical module, shared by its entire basket.
    public sealed partial class SharedTerminal
    {
        internal static readonly ConditionalWeakTable<LocoResourceModule,SharedTerminal> Index=new ConditionalWeakTable<LocoResourceModule,SharedTerminal>();
        static readonly List<WeakReference<SharedTerminal>> live=new List<WeakReference<SharedTerminal>>();
        [ThreadStatic] internal static SharedTerminal InProgress;
        readonly Binding custom;
        string originalLabel;
        bool authorized;
        // True only for pre-0.3.0 fixed-grade cabinet copies, which are no longer created.
        public bool Dedicated {get;}
        string yard;
        // Nearest station yard of this service point. Empty until stations have loaded.
        public string Yard
        {
            get
            {
                if(string.IsNullOrEmpty(yard) && Station && Station.pitstop)yard=Locations.Yard(Station.pitstop.transform.position);
                return yard??"";
            }
        }
        // A yard-assigned grade is selected: it is sold under the fixed-cabinet checks.
        internal bool Guarded => Dedicated || Api.GetFuel(SelectedId)?.Dedicated==true;
        internal static readonly ConditionalWeakTable<LocoResourceModule,FuelType> FixedGrades=new ConditionalWeakTable<LocoResourceModule,FuelType>();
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
                if(Allowed(DefaultId))yield return DefaultId;
                if(Dedicated)yield break;
                foreach(var x in Api.GetFuelGroup(Group))
                    if(x.Id!=DefaultId && (!x.Dedicated || x.OfferedAt(Yard)) && Allowed(x.Id)) yield return x.Id;
            }
        }
        // At a service point with a fluid selector, the oil terminal offers only what fits the chosen tank:
        // the standard oil and engine grades for the engine, a circuit's grades for its reservoir.
        internal bool Allowed(string id)
        {
            if(!Native || Group!="dv.oil" || !Station)return true;
            var target=FluidSelector.Target(Station);
            if(target==FluidSelector.None)return true;
            return (id==DefaultId?null:Api.GetFuel(id)?.Circuit)==target;
        }
        internal SharedTerminal(LocoResourceModule m,PitStopStation s,string group,Binding owner)
        {
            Module=m; Station=s; Group=group; custom=owner;
            Dedicated=FixedGrades.TryGetValue(m,out var fixedFuel);
            DefaultId=SelectedId=fixedFuel?.Id??owner?.initial.Id??group;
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
        internal static string Reject(string id,string group,string original,bool pending,string yard=null)
        {
            if(pending)return "Pay or cancel the current order first";
            var f=id==null?null:Api.GetFuel(id);
            if(id==null || (id!=original && (f?.Group!=group || (f.Dedicated && !f.OfferedAt(yard)))))return "Incompatible fuel group";
            return Api.MissingLicense(id);
        }
        // One message whenever the selected vehicle can't take a grade, on every terminal.
        internal const string NoTank="No compatible tank";
        public bool TrySelect(string id,out string reason)
        {
            if(Dedicated){reason="This terminal sells one grade";return false;}
            if(!Module || !Station || Api.GetSharedTerminal(Module)!=this || !Station.pitstop){reason="Terminal not connected";return false;}
            if(!Allowed(id)){reason="Choose that tank on the fluid selector";return false;}
            bool car=Station.pitstop.IsOccupied && Car;
            if(car && Native && !Supports(id)){reason=NoTank;return false;}
            reason=Reject(id,Group,DefaultId,HasBasket,Yard);
            if(reason!=null)return false;
            if(car && (Api.GetFuel(id)?.RefuseFor(Car)!=null || (custom!=null && Api.GetTank(Car,id)==null))){reason=NoTank;return false;}
            Set(id);
            return true;
        }
        void Set(string id)
        {
            bool circuitChange=Native && (SelectedCircuit!=null || Api.GetFuel(id)?.Circuit!=null);
            SelectedId=id;
            chosenFor=id==DefaultId?null:Car;
            if(custom!=null)custom.fuel=Api.GetFuel(id);
            if(Module && Station && Station.pitstop.IsOccupied && Car && BasePrice>=0)
            {
                Module.UpdateResourcePricePerUnit(Car,BasePrice);
                if(custom!=null || circuitChange)Station.DisplayLatestCarParamsReport(false);
            }
            // No vehicle: the price is unknown until one arrives, but the label follows the knob.
            else if(Module)Module.UpdateResourcePricePerUnit(null,BasePrice>=0?BasePrice:LocoResourceModule.UNKNOWN_PRICE);
        }
        void Reset() => RestoreDefault(true);
        // A grade chosen for one vehicle, or with none present, is kept for this one only if it can take it.
        bool Fits(string id,TrainCar car)=>Reject(id,Group,DefaultId,false,Yard)==null && Api.GetFuel(id)?.RefuseFor(car)==null
            && (!Native || Supports(id)) && (custom==null || Api.GetTank(car,id)!=null);
        // The pit runs CarExit then CarEnter whenever a car's trigger re-enters, even for a car that never
        // left. Keep the chosen grade for the same car and go back to the standard resource for another.
        TrainCar chosenFor;
        void Exited(){}
        void Entered()
        {
            if(SelectedId==DefaultId)return;
            var car=Car;
            if(car && (chosenFor==null || ReferenceEquals(car,chosenFor)) && Fits(SelectedId,car))
            { chosenFor=car; return; }
            Reset();
        }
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
            if(Module && originalLabel!=null)Module.resourceTypeText.text=StandardName??originalLabel;
        }
        // The group's name for its standard resource, or null for the game's own label.
        internal string StandardName => Native ? Api.GetGroup(Group)?.StandardNameFor(Station && Station.pitstop && Station.pitstop.IsOccupied?Car:null) : null;
        internal static float Quote(float price,FuelType grade) => grade==null || price<=0?price:grade.Quote(price);

        // The game's INCOMPATIBLE (the vehicle holds none of this resource) reads the same as a refused grade, on
        // every fuel, coal, water, oil, sand and charging terminal. Repair terminals keep the game's text. Runs
        // before the other status patches, so a missing license or an interlock still shows its own reason.
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateStatusText")]
        internal static class Incompatible
        {
            static readonly string text=NoTank.ToUpperInvariant();
            internal static bool Is(LocoResourceModule m)=>m.IsTrainPresent && m.AbsoluteMaxValue==0 && Rules.Stock.ContainsValue(m.resourceType);
            [HarmonyPriority(Priority.First)]
            static void Postfix(LocoResourceModule __instance)
            { if(Is(__instance))__instance.statusText.text=text; }
        }

        [HarmonyPatch(typeof(LocoResourceModule),"ConnectTo")]
        internal static class Connect
        {
            static void Postfix(LocoResourceModule __instance,PitStopStation __0)
            {
                if(Index.TryGetValue(__instance,out var previous))
                {
                    if(previous.Station && previous.Station.pitstop)
                    { previous.Station.pitstop.CarExited-=previous.Exited; previous.Station.pitstop.CarEntered-=previous.Entered; }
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
                __0.pitstop.CarExited+=t.Exited;
                __0.pitstop.CarEntered+=t.Entered;
                if(t.StandardName!=null && __instance.resourceTypeText)
                {
                    t.originalLabel=__instance.resourceTypeText.text;
                    __instance.resourceTypeText.text=t.StandardName;
                }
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
                var standard=t.StandardName;
                if(f==null && t.originalLabel==null && standard==null)
                {
                    if(t.Station.pitstop.IsOccupied && !string.IsNullOrEmpty(m.resourceTypeText.text))
                        m.Data.resourceName=m.resourceTypeText.text;
                    return;
                }
                if(t.originalLabel==null)t.originalLabel=m.resourceTypeText.text;
                string label=f?.Label()??standard??t.originalLabel;
                m.resourceTypeText.text=label;
                m.Data.resourceName=label;
                if(t.Guarded && t.Station.pitstop.IsOccupied)m.Data.car=t.Car;
                if(!m.Data.resourceIcon)m.Data.resourceIcon=m.resourceType.ToV2().resourceIcon;
                if(f==null && standard==null)t.originalLabel=null;
            }
        }

        [HarmonyPatch(typeof(CashRegisterWithModules),"Buy")]
        internal static class Payment
        {
            static bool Prefix(CashRegisterWithModules __instance,ref bool __result)
            {
                foreach(var module in __instance.registerModules)
                {
                    if(!(module is LocoResourceModule m) || !Index.TryGetValue(m,out var t) || !t.HasBasket || Draining.Has(m))continue;
                    if(t.Native ? (!t.Dedicated && t.SelectedId==t.DefaultId) : !t.Guarded)continue;
                    bool valid=false;
                    try
                    {
                        // A new-group cabinet's own Binding checks tanks and prices. Here: license and yard stock.
                        valid=t.Station.pitstop.IsOccupied && Api.MissingLicense(t.SelectedId)==null &&
                            Api.GetFuel(t.SelectedId)?.RefuseFor(t.Car)==null &&
                            Api.HasLicense("general:ManualService") &&
                            (t.Native ? t.CheckDedicatedOrder() && t.PrepareFluidOrder() : t.WithinStock());
                    }
                    catch(Exception e){Main.WarnOnce("Invalid fluid order "+e.Message);}
                    t.authorized=valid;
                    if(!valid)
                    {
                        __result=false;
                        __instance.Cancel();
                        t.Reset();
                        return false;
                    }
                }
                return true;
            }
            static void Finalizer(CashRegisterWithModules __instance)
            {
                if(__instance.registerModules==null)return;
                foreach(var item in __instance.registerModules)
                    if(item is LocoResourceModule m && Index.TryGetValue(m,out var t)){t.authorized=false;t.orders.Clear();}
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"GetBoughtResource")]
        internal static class Delivery
        {
            [HarmonyPriority(Priority.First)]
            static bool Prefix(LocoResourceModule __instance,out SharedTerminal __state)
            {
                __state=InProgress;
                InProgress=Api.GetSharedTerminal(__instance);
                if(!Draining.Has(__instance))EngineSounds.BeforeDelivery(InProgress);
                if(InProgress?.Guarded!=true || Draining.Has(__instance))return true;
                if(!InProgress.authorized)return false;
                InProgress.authorized=false;
                saleModule=__instance;saleYard=InProgress.Yard;saleId=InProgress.SelectedId;saleUnits=__instance.GetTotalUnitsInBasket();
                return true;
            }
            // Runs only when the paid delivery itself completed without an exception.
            static void Postfix(LocoResourceModule __instance)
            {
                try { EngineSounds.AfterDelivery(Api.GetSharedTerminal(__instance)); } catch(Exception e){ Main.WarnOnce("Engine sound: "+e.Message); }
                if(!ReferenceEquals(saleModule,__instance))return;
                saleModule=null;
                Api.Sold(saleYard,saleId,saleUnits);
            }
            static void Finalizer(SharedTerminal __state){ InProgress=__state; saleModule=null; EngineSounds.Clear(); }
        }
    }
}
