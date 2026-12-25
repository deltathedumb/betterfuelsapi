using FuelType = ServiceAPI.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using DV.ThingTypes;

namespace ServiceAPI
{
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
        // The icon on top of its terminal. Null takes the fuel's. See TerminalDef.Icon.
        public string Icon;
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
            Rules.Id(Id); Rules.Id(Fuel); Icons.Check(Icon,"Stop "+Id); Licenses.Check();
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

    internal sealed class Pack
    {
        public CustomGroup[] Groups = Array.Empty<CustomGroup>();
        public Fuel[] Fuels = Array.Empty<Fuel>();
        public TankSpec[] Tanks = Array.Empty<TankSpec>();
        public EngineSpec[] Engines=Array.Empty<EngineSpec>();
        public BurnerSpec[] Burners = Array.Empty<BurnerSpec>();
        public FeedSpec[] Feeds = Array.Empty<FeedSpec>();
        public Stop[] Stops = Array.Empty<Stop>();
        internal static Pack Parse(string json)
        {
            var pack=JsonConvert.DeserializeObject<Pack>(json,new JsonSerializerSettings {
                MissingMemberHandling=MissingMemberHandling.Error,TypeNameHandling=TypeNameHandling.None,
                MaxDepth=24,CheckAdditionalContent=true});
            if (pack==null) throw new InvalidDataException("Empty pack");
            // Fuels of a group declared in the same pack are checked when they are registered.
            foreach (var f in pack.Fuels) if(f.Group==null || Api.GetGroup(f.Group)!=null || f.Group.StartsWith("dv.")) f.Check();
            foreach (var e in pack.Engines) e.Check();
            foreach (var b in pack.Burners) b.Check();
            foreach (var t in pack.Tanks) t.Check();
            foreach (var x in pack.Feeds) x.Check();
            foreach (var s in pack.Stops) if (s.Enabled) s.Check();
            return pack;
        }
    }

    public sealed class Tank
    {
        public FuelType Fuel {get;}
        public float Capacity {get;}
        internal double precise;
        public float Amount => (float)precise;
        public float Free => (float)(Capacity-precise);
        public float MassKg => Amount*Fuel.KgPerUnit;
        public float EnergyMJ => Amount*Fuel.MJPerUnit;
        internal Tank(FuelType fuel,float capacity,float amount)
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
