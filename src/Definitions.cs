using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using DV.ThingTypes;

namespace BetterFuelsApi
{
    public sealed class LicenseRule
    {
        public string[] All = Array.Empty<string>(), Any = Array.Empty<string>();
        public string Missing(Func<string,bool> has)
        {
            foreach (var key in All) if (!has(key)) return key;
            if (Any.Length != 0 && !Any.Any(has)) return string.Join(" / ",Any);
            return null;
        }
        internal void Check()
        {
            foreach (var key in All.Concat(Any))
                if (key == null || !Regex.IsMatch(key,@"^(general|job|custom):[^:\s]+$"))
                    throw new ArgumentException("Expected general:ID, job:ID or custom:ID");
        }
    }

    public sealed class Fuel
    {
        public string Id, Name, Unit, Group;
        public float? StockPriceFactor;
        public float Price, KgPerUnit, MJPerUnit;
        public string Kind="combustible";
        [JsonIgnore] public bool Combustible => Kind=="combustible";
        public float PowerRatio=1;
        public float IgnitionC=250, SustainC=150, Efficiency=1, MaxBurnPerSecond=1, AirKgPerUnit=0;
        public LicenseRule Licenses = new LicenseRule();
        internal void Check()
        {
            Rules.Id(Id);
            if (Group!=null) {
                Rules.Id(Group);
                if (Group.StartsWith("dv.") && !Rules.Stock.ContainsKey(Group)) throw new ArgumentException("Unknown shared slot "+Group);
                if ((Group=="dv.diesel" || Group=="dv.coal") && !Combustible) throw new ArgumentException("Engine grades must be combustible");
                if (Group=="dv.charge" && Kind!="electric") throw new ArgumentException("Charge requires electric fuel");
            }
            if(StockPriceFactor.HasValue && !Rules.Positive(StockPriceFactor.Value))throw new ArgumentException("Invalid stock price factor");
            if ((Kind!="combustible" && Kind!="electric" && Kind!="inert") || (Combustible && !Rules.Positive(MJPerUnit)) || !Rules.Positive(PowerRatio)) throw new ArgumentException("Invalid fuel kind, energy or power ratio");
            if (Id.StartsWith("dv.",StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(Name)
                || string.IsNullOrWhiteSpace(Unit) || !Rules.Positive(Price) ||
                !Rules.NonNegative(KgPerUnit) || !Rules.NonNegative(MJPerUnit)
                || !Rules.Finite(IgnitionC) || !Rules.Finite(SustainC) || SustainC>IgnitionC
                || !Rules.Positive(Efficiency) || Efficiency>1 || !Rules.Positive(MaxBurnPerSecond)
                || !Rules.NonNegative(AirKgPerUnit))
                throw new ArgumentException("Invalid fuel or reserved dv. prefix: "+Id);
            Licenses.Check();
        }
    }

    public sealed class TankSpec
    {
        public string Fuel;
        public string[] Liveries = Array.Empty<string>();
        public float Capacity, Initial;
        internal void Check()
        {
            Rules.Id(Fuel);
            if (Fuel.StartsWith("dv.") || !Rules.Positive(Capacity) || !Rules.NonNegative(Initial)
                || Initial > Capacity || Liveries.Length == 0 || Liveries.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Invalid tank for "+Fuel);
        }
    }

    public sealed class Stop
    {
        public string Id, Fuel, Template = "Oil", Yard, SourceContains;
        public bool Enabled = true, KeepOtherModules;
        public float[] Absolute, Offset, SourceNear;
        public float SourceRadius = 30, Yaw, Rate, PriceMultiplier = 1;
        public float? Price;
        public string Equipment = "stock", Bundle, Prefab, Factory, RayOrigin, FlowObject, SocketTag;
        public float RayLength = 4, Scale = 1;
        public float[] ModelOffset = {0,0,0}, ModelRotation = {0,0,0};
        public string[] Hide = Array.Empty<string>();
        public LicenseRule Licenses = new LicenseRule();
        [JsonIgnore] internal string Folder;
        internal ResourceType Slot => (ResourceType)Enum.Parse(typeof(ResourceType), Template);
        internal bool Native => Rules.Stock.ContainsKey(Fuel);
        internal bool HasModel => Factory != null || Bundle != null;
        internal void Check()
        {
            Rules.Id(Id); Rules.Id(Fuel); Licenses.Check();
            if (!Rules.Stock.Values.Any(x=>x.ToString()==Template))
                throw new ArgumentException("Unknown terminal template "+Template);
            if (Fuel.StartsWith("dv.") && !Native) throw new ArgumentException("Unknown DV fuel "+Fuel);
            if (Native && Rules.Stock[Fuel]!=Slot) throw new ArgumentException("Stock fuel must match template");
            if (Equipment!="stock" && Equipment!="platform" && Equipment!="ray" && Equipment!="plug")
                throw new ArgumentException("Unknown equipment mode "+Equipment);
            if ((Absolute==null)==(Offset==null)) throw new ArgumentException("Supply either Absolute or Offset");
            Rules.Vector(Absolute??Offset); Rules.Vector(ModelOffset); Rules.Vector(ModelRotation);
            if (SourceNear!=null) Rules.Vector(SourceNear);
            if (!Rules.Positive(SourceRadius)||!Rules.Positive(Scale)||!Rules.Positive(RayLength)
                || !Rules.NonNegative(Rate)||!Rules.Positive(PriceMultiplier)||!Rules.Finite(Yaw)
                || (Price.HasValue&&!Rules.Positive(Price.Value))) throw new ArgumentException("Invalid stop numbers");
            if ((Bundle==null)!=(Prefab==null) || (Factory!=null && Bundle!=null))
                throw new ArgumentException("Use a Factory or Bundle + Prefab");
            if ((Equipment=="ray" || Equipment=="plug" || FlowObject!=null) && !HasModel)
                throw new ArgumentException("A model is required");
            if (Equipment=="ray" && string.IsNullOrEmpty(RayOrigin)) throw new ArgumentException("Missing RayOrigin");
            if (Hide==null || Hide.Any(string.IsNullOrEmpty)) throw new ArgumentException("Invalid Hide list");
        }
    }

    internal static class Rules
    {
        internal static readonly Dictionary<string,ResourceType> Stock = new Dictionary<string,ResourceType>{
            {"dv.diesel",ResourceType.Fuel},{"dv.water",ResourceType.Water},{"dv.coal",ResourceType.Coal},
            {"dv.charge",ResourceType.ElectricCharge},{"dv.oil",ResourceType.Oil},{"dv.sand",ResourceType.Sand}};
        internal static void Id(string s)
        {
            if (s==null || !Regex.IsMatch(s,@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,95}\z"))
                throw new ArgumentException("Invalid ID "+s);
        }
        internal static bool Finite(float v) => !float.IsNaN(v)&&!float.IsInfinity(v);
        internal static bool NonNegative(float v) => Finite(v)&&v>=0;
        internal static bool Positive(float v) => Finite(v)&&v>0;
        internal static void Vector(float[] v)
        {
            if (v==null||v.Length!=3||!v.All(Finite)) throw new ArgumentException("Expected finite [x,y,z]");
        }
        internal static string AssetPath(string folder,string path)
        {
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("A bundle requires the caller’s asset folder");
            var root=Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
            var file=Path.GetFullPath(Path.Combine(root,path));
            if (Path.IsPathRooted(path)|| !file.StartsWith(root,StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Bundle must be inside the pack folder");
            return file;
        }
    }

    internal sealed class Pack
    {
        public Fuel[] Fuels = Array.Empty<Fuel>();
        public TankSpec[] Tanks = Array.Empty<TankSpec>();
        public EngineSpec[] Engines=Array.Empty<EngineSpec>();
        public BurnerSpec[] Burners = Array.Empty<BurnerSpec>();
        public Stop[] Stops = Array.Empty<Stop>();
        internal static Pack Parse(string json)
        {
            var pack=JsonConvert.DeserializeObject<Pack>(json,new JsonSerializerSettings {
                MissingMemberHandling=MissingMemberHandling.Error,TypeNameHandling=TypeNameHandling.None,
                MaxDepth=24,CheckAdditionalContent=true});
            if (pack==null) throw new InvalidDataException("Empty pack");
            foreach (var f in pack.Fuels) f.Check();
            foreach (var e in pack.Engines) e.Check();
            foreach (var b in pack.Burners) b.Check();
            foreach (var t in pack.Tanks) t.Check();
            foreach (var s in pack.Stops) if (s.Enabled) s.Check();
            return pack;
        }
    }

    public sealed class Tank
    {
        public Fuel Fuel {get;}
        public float Capacity {get;}
        internal double precise;
        public float Amount => (float)precise;
        public float Free => (float)(Capacity-precise);
        public float MassKg => Amount*Fuel.KgPerUnit;
        public float EnergyMJ => Amount*Fuel.MJPerUnit;
        internal Tank(Fuel fuel,float capacity,float amount)
        {
            if (!Rules.Positive(capacity)||!Rules.NonNegative(amount)) throw new ArgumentException("Invalid tank");
            Fuel=fuel; Capacity=capacity; Restore(amount);
        }
        internal void Restore(float value) { if (Rules.NonNegative(value)) precise=Math.Min(Capacity,value); }
        public float Consume(float requested)
        {
            if (!Rules.Positive(requested)) return 0;
            var used=Math.Min(requested,precise);
            precise-=used; return (float)used;
        }
        internal bool CanAccept(float units) => Rules.Positive(units) && units<=Free;
        internal void Deliver(float units)
        {
            if (!CanAccept(units)) throw new InvalidOperationException("Tank capacity changed");
            precise=Math.Min(Capacity,precise+units);
        }
    }
}
