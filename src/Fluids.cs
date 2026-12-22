using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using HarmonyLib;
using DV.ThingTypes;
using DV.CashRegister;
using Newtonsoft.Json.Linq;

namespace BetterFuelsApi
{
    // One homogeneous fluid supply. The host saves it alongside the owning component.
    public sealed class FluidReservoir
    {
        double litres;
        public string Circuit {get;}
        public float Capacity {get;}
        public float Amount => (float)litres;
        public float Free => Math.Max(0,Capacity-Amount);
        public float ServiceLife {get;private set;}=1;
        public FluidReservoir(string circuit,float capacity,float initial=0)
        {
            Rules.Id(circuit);
            if(!Rules.Positive(capacity)||!Rules.NonNegative(initial)||initial>capacity)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            Circuit=circuit; Capacity=capacity; litres=initial;
        }
        public bool CanAccept(FuelType grade,float amount) =>
            grade!=null && grade.Circuit==Circuit && grade.Kind=="inert" && Rules.Positive(amount) &&
            Rules.ValidLife(grade.ServiceLife) && amount<=Free;
        public bool TryFill(FuelType grade,float amount)
        {
            if(!CanAccept(grade,amount))return false;
            ServiceLife=(float)((litres*ServiceLife+(double)amount*grade.ServiceLife)/(litres+amount));
            litres=Math.Min(Capacity,litres+amount);
            return true;
        }
        public float Consume(float amount)
        {
            if(!Rules.Positive(amount))return 0;
            double used=Math.Min(litres,amount);
            litres-=used;
            if(litres<=0)ServiceLife=1;
            return (float)used;
        }
        public JObject Save() => new JObject{["circuit"]=Circuit,["litres"]=litres,["life"]=ServiceLife};
        public bool Restore(JObject value)
        {
            if(value?["circuit"]?.Type!=JTokenType.String || (string)value["circuit"]!=Circuit)return false;
            var a=value["litres"];var q=value["life"];
            bool Numeric(JToken x)=>x?.Type==JTokenType.Float || x?.Type==JTokenType.Integer;
            if(!Numeric(a)||!Numeric(q)||!Rules.NonNegative((float)a)||!Rules.ValidLife((float)q))return false;
            litres=Math.Min(Capacity,(double)a); ServiceLife=litres>0?(float)q:1;
            return true;
        }
    }

    public enum OilSupplyMode { Auto, Shared, Separate }

    public static partial class Api
    {
        // Locomotive authors can declare their preferred plumbing without importing a content mod.
        static readonly Dictionary<string,OilSupplyMode> OilModes=new Dictionary<string,OilSupplyMode>();
        public static void RegisterOilMode(string liveryId,OilSupplyMode mode)
        {
            if(string.IsNullOrWhiteSpace(liveryId) || !Enum.IsDefined(typeof(OilSupplyMode),mode))
                throw new ArgumentException("Expected a livery ID and a valid oil supply mode");
            OilModes.Add(liveryId,mode);
        }
        public static OilSupplyMode? GetOilMode(string liveryId) =>
            liveryId!=null && OilModes.TryGetValue(liveryId,out var m)?m:(OilSupplyMode?)null;

        static readonly Dictionary<string,Func<TrainCar,FluidReservoir>> Circuits=new Dictionary<string,Func<TrainCar,FluidReservoir>>();
        // name is shown on the fluid selector, for example "HYDRAULIC OIL". Left out, the ID is shown.
        public static void RegisterFluidCircuit(string id,Func<TrainCar,FluidReservoir> resolve,string name=null)
        {
            Rules.Id(id);
            if(resolve==null)throw new ArgumentNullException(nameof(resolve));
            if(name!=null && (string.IsNullOrWhiteSpace(name) || name.Length>18))throw new ArgumentException("Circuit name: up to 18 characters");
            Main.Fluids();
            Circuits.Add(id,resolve);
            CircuitNames[id]=name??id.ToUpperInvariant();
            Main.FluidSelectors();
        }
        internal static readonly Dictionary<string,string> CircuitNames=new Dictionary<string,string>();
        internal static bool HasCircuits => Circuits.Count>0;
        public static FluidReservoir GetFluidReservoir(TrainCar car,string circuit)
        {
            if(!car || circuit==null || !Circuits.TryGetValue(circuit,out var get))return null;
            try { var r=get(car);return r?.Circuit==circuit?r:null; }
            catch(Exception e){Main.WarnOnce("Cannot resolve "+circuit+" "+e.Message);return null;}
        }
        // Every registered circuit that resolves a reservoir for this car.
        internal static List<FluidReservoir> ReservoirsOf(TrainCar car)
        {
            var list=new List<FluidReservoir>();
            if(!car)return list;
            foreach(var id in Circuits.Keys)
            {
                var r=GetFluidReservoir(car,id);
                if(r!=null && !list.Contains(r))list.Add(r);
            }
            return list;
        }
    }

    public sealed partial class SharedTerminal
    {
        // Non-native reservoirs share the oil equipment, never the engine's physical contents.
        public string SelectedCircuit => Native?Api.GetFuel(SelectedId)?.Circuit:null;
        public bool Supports(string id)
        {
            if(!Native || id==null || !Station || !Station.pitstop || !Car)return false;
            var f=Api.GetFuel(id);
            if(Dedicated && id!=DefaultId || f?.Dedicated==true && !f.OfferedAt(Yard))return false;
            if(id!=DefaultId && f?.Group!=Group)return false;
            if(f?.Circuit!=null)return Api.GetFluidReservoir(Car,f.Circuit)!=null;
            return SelectedCircuit!=null ? originalCapacity>0 : Module.AbsoluteMaxValue>0;
        }
        float originalCapacity;
        readonly LocoParameterData fluidView=new LocoParameterData(0,0);
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourceModule")]
        internal static class ShowFluid
        {
            static void Prefix(LocoResourceModule __instance,ref LocoParameterData __0)
            {
                if(!Index.TryGetValue(__instance,out var t)||!t.Native || t.Group!="dv.oil")return;
                t.originalCapacity=__0?.maxValue??0;
                var circuit=t.SelectedCircuit;
                if(circuit==null)return;
                var r=Api.GetFluidReservoir(t.Car,circuit);
                if(r==null || Api.MissingLicense(t.SelectedId)!=null){__0=null;return;}
                t.fluidView.value=r.Amount;t.fluidView.maxValue=r.Capacity;
                __0=t.fluidView;
            }
        }
        sealed class Order
        {
            public FluidReservoir Target;
            public FuelType Grade;
            public float Litres;
        }
        readonly Dictionary<CarPitStopParametersBase,Order> orders=new Dictionary<CarPitStopParametersBase,Order>();
        internal static List<CashRegisterModule.CashRegisterModuleData> RowsOf(LocoResourceModule m)=>Rows(m);
        static readonly AccessTools.FieldRef<LocoResourceModule,List<CashRegisterModule.CashRegisterModuleData>> Rows=
            AccessTools.FieldRefAccess<LocoResourceModule,List<CashRegisterModule.CashRegisterModuleData>>("resourceData");
        static readonly AccessTools.FieldRef<PitStop,List<TrainCar>> CarsAtPit=
            AccessTools.FieldRefAccess<PitStop,List<TrainCar>>("carList");
        internal bool PrepareFluidOrder()
        {
            orders.Clear();
            var circuit=SelectedCircuit;
            if(circuit==null)return true;
            var pit=Station.pitstop;
            var rows=Rows(Module);
            var cars=CarsAtPit(pit);
            var grade=Api.GetFuel(SelectedId);
            var seen=new HashSet<FluidReservoir>();
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                if(row.unitsToBuy==0)continue;
                if(i>=cars.Count || !row.car || !ReferenceEquals(row.car,cars[i]) || row.car.preventService ||
                   !Rules.NonNegative(row.TotalPrice) || !Rules.NonNegative(row.pricePerUnit) ||
                   row.pricePerUnit!=Quote(BasePrice,grade))return false;
                var r=Api.GetFluidReservoir(row.car,circuit);
                if(r==null || !seen.Add(r) || !r.CanAccept(grade,row.unitsToBuy))return false;
                var p=pit.GetCarParameters(i);
                if(!p || orders.ContainsKey(p))return false;
                orders.Add(p,new Order{Target=r,Grade=grade,Litres=row.unitsToBuy});
            }
            return orders.Count>0;
        }
        [HarmonyPatch(typeof(PitStopStation),"UpdateParameter")]
        internal static class FillFluid
        {
            static bool Prefix(PitStopStation __instance,CarPitStopParametersBase __0,ResourceType __1,float __2)
            {
                var t=InProgress;
                if(t==null || t.SelectedCircuit==null || !ReferenceEquals(t.Station,__instance) || t.Module.resourceType!=__1)return true;
                // Suppress the native oil write even if a second mod replays a stale row.
                if(__0 && t.orders.TryGetValue(__0,out var order) && __2==order.Litres)
                {
                    t.orders.Remove(__0);
                    if(!order.Target.TryFill(order.Grade,__2))Main.WarnOnce("Fluid reservoir changed during checkout.");
                }
                return false;
            }
        }
    }
}
