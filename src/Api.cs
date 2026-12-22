using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DV;
using DV.Utils;
using DV.CashRegister;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BetterFuelsApi
{
    public sealed class StopContext
    {
        public Stop Definition {get;internal set;}
        public PitStopStation Station {get;internal set;}
        public CashRegisterWithModules Register {get;internal set;}
        public LocoResourceModule Terminal {get;internal set;}
        public Transform Mount {get;internal set;}
        public GameObject Model {get;internal set;}
        public TrainCar Selected => Station.pitstop.IsOccupied ? Station.pitstop.SelectedCar : null;
        // Return a brief reason to inhibit flow. Called on the Unity main thread.
        public Func<TrainCar,string> Interlock;
    }

    public static partial class Api
    {
        internal static readonly Dictionary<string,FuelType> Fuels = new Dictionary<string,FuelType>();
        internal static readonly Dictionary<string,Stop> Stops = new Dictionary<string,Stop>();
        internal static readonly Dictionary<string,Func<StopContext,GameObject>> Models = new Dictionary<string,Func<StopContext,GameObject>>();
        static readonly Dictionary<string,Func<bool>> Checks = new Dictionary<string,Func<bool>>();
        static readonly Dictionary<string,Dictionary<string,TankSpec>> Specs = new Dictionary<string,Dictionary<string,TankSpec>>();
        static readonly ConditionalWeakTable<TrainCar,CarTanks> Cars = new ConditionalWeakTable<TrainCar,CarTanks>();
        internal const string SaveKey="net.pixelateddream.BetterFuelsApi.v1";
        public static event Action<StopContext,TrainCar,float> Delivered;
        public static event Action<StopContext> StopCreated;
        public static IEnumerable<FuelType> RegisteredFuels => Fuels.Values;
        public static FuelType GetFuel(string id) =>
            id!=null && (Fuels.TryGetValue(id,out var f) || (Aliases.TryGetValue(id,out var renamed) && Fuels.TryGetValue(renamed,out f)))?f:null;
        static readonly Dictionary<string,string> Aliases=new Dictionary<string,string>();
        // Lets saves that name a fuel by an old ID find it under its new one. GetFuel follows the alias.
        // True for a locomotive with a firebox (steam). Tenders and wagons are false.
        public static bool IsSteam(TrainCar car)
        {
            if(!car)return false;
            if(SteamCars.TryGetValue(car,out var known))return (bool)known;
            var flow=car.SimController?car.SimController.simFlow:null;
            bool steam=flow?.OrderedSimComps!=null && flow.OrderedSimComps.Any(c=>c is LocoSim.Implementations.Firebox);
            if(flow!=null)SteamCars.Add(car,steam);
            return steam;
        }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TrainCar,object> SteamCars=new System.Runtime.CompilerServices.ConditionalWeakTable<TrainCar,object>();
        public static void RegisterFuelAlias(string oldId,string newId)
        {
            Rules.Id(oldId); Rules.Id(newId);
            if(oldId==newId || Fuels.ContainsKey(oldId)) throw new ArgumentException("Alias "+oldId+" is a registered fuel ID");
            Aliases[oldId]=newId;
        }
        // Register a fuel type. Its group is created as a CustomGroup if no mod registered it first.
        public static void RegisterFuel(FuelType f)
        {
            if(f==null)throw new ArgumentNullException(nameof(f));
            if(f.Registered || Fuels.ContainsKey(f.Id??""))throw new ArgumentException("Duplicate fuel "+f.Id);
            bool created=f.Group!=null && GetGroup(f.Group)==null;
            EnsureGroup(f);
            // Check and install the hooks it needs first, so a failure leaves nothing half registered.
            try { f.Check(); Main.ForFuel(f); }
            catch { if(created)Groups.Remove(f.Group); throw; }
            Fuels.Add(f.Id,f);
            f.Registered=true;
        }
        public static void RegisterStop(Stop s,string assetFolder=null)
        {
            if (!s.Enabled) return;
            s.Check();
            if (s.Bundle!=null) Rules.AssetPath(assetFolder,s.Bundle);
            if (Stops.ContainsKey(s.Id)) throw new ArgumentException("Duplicate stop "+s.Id);
            Main.Stations();
            s.Folder=assetFolder; Stops.Add(s.Id,s);
        }
        public static void RegisterModel(string id,Func<StopContext,GameObject> factory)
        {
            Rules.Id(id); Models.Add(id,factory??throw new ArgumentNullException(nameof(factory)));
        }
        public static void RegisterLicense(string id,Func<bool> owned)
        {
            Rules.Id(id); Checks.Add(id,owned??throw new ArgumentNullException(nameof(owned)));
        }
        public static void RegisterTank(TankSpec spec)
        {
            spec.Check();
            Main.Tanks();
            foreach (var id in spec.Liveries.Distinct())
            {
                if (!Specs.TryGetValue(id,out var configs)) Specs.Add(id,configs=new Dictionary<string,TankSpec>());
                configs.Add(spec.Fuel,spec);
            }
        }
        /// Parse definitions supplied by a dependent mod. The caller owns all asset paths.
        public static void RegisterDefinitions(string json,string assetFolder=null)
        {
            Install(Pack.Parse(json),assetFolder);
        }
        public static string GetServicePointReport() => Locations.Report();
        public static string GetStopStatus(string id) =>
            Stops.TryGetValue(id,out var s) ? Locations.Status(s) : "Unregistered";
        internal static void Install(Pack p,string folder)
        {
            var fids=new HashSet<string>(Fuels.Keys);
            var sids=new HashSet<string>(Stops.Keys);
            var used=new HashSet<string>();
            foreach (var f in p.Fuels) if (!fids.Add(f.Id)) throw new ArgumentException("Duplicate fuel "+f.Id);
            foreach (var s in p.Stops.Where(x=>x.Enabled))
            {
                if(!sids.Add(s.Id)) throw new ArgumentException("Duplicate stop "+s.Id);
                if(s.Bundle!=null) Rules.AssetPath(folder,s.Bundle);
            }
            foreach (var t in p.Tanks) foreach (var livery in t.Liveries.Distinct())
                if (!used.Add(livery+"\n"+t.Fuel) || (Specs.TryGetValue(livery,out var d)&&d.ContainsKey(t.Fuel)))
                    throw new ArgumentException("Duplicate tank "+livery+" / "+t.Fuel);
            var burnerIds=new HashSet<string>(Burners.Keys);
            foreach (var b in p.Burners) foreach(var l in b.Liveries)
                if(!burnerIds.Add(l)) throw new ArgumentException("Duplicate burner "+l);
            var engineIds=new HashSet<string>(Engines.Keys);
            foreach (var e in p.Engines) foreach(var l in e.Liveries)
                if(!engineIds.Add(l)) throw new ArgumentException("Duplicate engine spec "+l);
            var feedIds=new HashSet<string>();
            foreach (var x in p.Feeds) foreach(var l in x.Liveries.Distinct())
                if(!feedIds.Add(l+"\n"+x.Key) || HasFeed(l,x.Key)) throw new ArgumentException("Duplicate feed "+l+" / "+x.Key);
            foreach(var e in p.Engines) RegisterEngine(e);
            foreach(var b in p.Burners) RegisterBurner(b);
            foreach(var g in p.Groups) RegisterFuelGroup(g);
            foreach(var f in p.Fuels) { f.Folder=folder; RegisterFuel(f); }
            foreach(var t in p.Tanks) RegisterTank(t);
            foreach(var x in p.Feeds) RegisterFeed(x);
            foreach(var s in p.Stops) RegisterStop(s,folder);
        }
        public static bool HasLicense(string key)
        {
            try
            {
                if (key.StartsWith("custom:")) return Checks.TryGetValue(key.Substring(7),out var test)&&test();
                var lm=SingletonBehaviour<LicenseManager>.Instance;
                if (!lm) return false;
                if (key.StartsWith("general:"))
                {
                    var id=key.Substring(8);
                    foreach (var l in Globals.G.Types.generalLicenses)
                        if (l && l.id==id) return lm.IsGeneralLicenseAcquired(l);
                    foreach (var l in Globals.G.Types.generalLicenses)
                        if (l && l.v1.ToString()==id) return lm.IsGeneralLicenseAcquired(l);
                }
                if (key.StartsWith("job:"))
                {
                    var id=key.Substring(4);
                    foreach (var l in Globals.G.Types.jobLicenses)
                        if (l && l.id==id) return lm.IsJobLicenseAcquired(l);
                    foreach (var l in Globals.G.Types.jobLicenses)
                        if (l && l.v1.ToString()==id) return lm.IsJobLicenseAcquired(l);
                }
            }
            catch(Exception ex) { Main.WarnOnce("License "+key+": "+ex.Message); }
            return false;
        }
        public static string MissingLicense(string fuelId)
        {
            if (Rules.Stock.ContainsKey(fuelId)) return null;
            var fuel=GetFuel(fuelId);
            return fuel==null ? "Unknown fuel "+fuelId : fuel.Licenses.Missing(HasLicense);
        }
        internal static void Notify(StopContext ctx,TrainCar car,float units)
        {
            if (Delivered==null) return;
            foreach(Action<StopContext,TrainCar,float> handler in Delivered.GetInvocationList())
                try { handler(ctx,car,units); } catch(Exception ex){ Main.WarnOnce(ex.ToString()); }
        }
        internal static void Created(StopContext ctx)
        {
            if (StopCreated==null) return;
            foreach(Action<StopContext> handler in StopCreated.GetInvocationList())
                try { handler(ctx); } catch(Exception ex){ Main.WarnOnce(ex.ToString()); }
        }

        sealed class CarTanks
        {
            public readonly Dictionary<string,Tank> Active=new Dictionary<string,Tank>();
            public JObject Data=new JObject();
        }
        static CarTanks State(TrainCar car) => Cars.GetValue(car,_=>new CarTanks());
        internal static void Forget(TrainCar car) => Cars.Remove(car);
        public static Tank AttachTank(TrainCar car,string fuelId,float capacity,float initial=0)
        {
            if (!car) throw new ArgumentNullException(nameof(car));
            var fuel=GetFuel(fuelId)??throw new ArgumentException("Unregistered fuel "+fuelId);
            Main.Tanks();
            var state=State(car);
            if (state.Active.TryGetValue(fuelId,out var existing)) return existing;
            var tank=new Tank(fuel,capacity,initial);
            ReadAmount(state.Data,tank);
            state.Active.Add(fuelId,tank);
            return tank;
        }
        public static Tank GetTank(TrainCar car,string fuelId)
        {
            if (!car) return null;
            if (Cars.TryGetValue(car,out var state)&&state.Active.TryGetValue(fuelId,out var t)) return t;
            if (!car.carLivery || !Specs.TryGetValue(car.carLivery.id,out var configs)
                || !configs.TryGetValue(fuelId,out var spec) || !Fuels.ContainsKey(fuelId)) return null;
            return AttachTank(car,fuelId,spec.Capacity,spec.Initial);
        }
        public static float Consume(TrainCar car,string fuelId,float units) => GetTank(car,fuelId)?.Consume(units)??0;
        // Every configured or runtime-attached custom tank on one car, ordered by fuel ID.
        internal static List<Tank> TanksOf(TrainCar car)
        {
            var list=new List<Tank>();
            if (!car) return list;
            if (car.carLivery && Specs.TryGetValue(car.carLivery.id,out var configs))
                foreach (var id in configs.Keys) { var t=GetTank(car,id); if (t!=null) list.Add(t); }
            if (Cars.TryGetValue(car,out var state))
                foreach (var t in state.Active.Values) if (!list.Contains(t)) list.Add(t);
            list.Sort((a,b)=>string.CompareOrdinal(a.Fuel.Id,b.Fuel.Id));
            return list;
        }
        static void ReadAmount(JObject data,Tank tank)
        {
            var token=data[tank.Fuel.Id];
            if (token!=null && (token.Type==JTokenType.Float || token.Type==JTokenType.Integer))
                tank.Restore((float)token);
        }
        internal static void Save(TrainCar car,JObject result)
        {
            if (result==null || !Cars.TryGetValue(car,out var state)) return;
            var json=(JObject)state.Data.DeepClone();
            foreach(var kv in state.Active) json[kv.Key]=kv.Value.precise;
            if (!json.HasValues) return;
            var nested=result["carState"] as JObject;
            if (nested==null) result["carState"]=nested=new JObject();
            nested[SaveKey]=json;
        }
        internal static void Restore(TrainCar car,JObject data)
        {
            if (!(data?[SaveKey] is JObject json)) return;
            var state=State(car);
            state.Data=(JObject)json.DeepClone();
            foreach(var tank in state.Active.Values) ReadAmount(state.Data,tank);
        }
    }
}
