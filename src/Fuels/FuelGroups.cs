using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DV.ThingTypes;
using Newtonsoft.Json;

namespace ServiceAPI
{
    // A family of fuels that share one supply: the same terminal, container and vehicles. Built-in groups wrap
    // the game's own resources (dv.diesel, dv.coal, dv.oil, dv.charge, dv.water, dv.sand). New groups, such as
    // fuel oil, derive from CustomGroup or are created automatically by their first fuel.
    //
    // Core structure, fixed for a group's lifetime: Id, Kind and Slot. Everything else is a setting a mod can
    // change at any time, or a virtual hook a subclass can override.
    public abstract class FuelGroup
    {
        public string Id {get;}
        // combustible, electric or inert. Every FuelType in the group has this kind.
        public string Kind {get;}
        // The game resource this group sells through, or null for a new group.
        public ResourceType? Slot {get;}
        [JsonIgnore] public bool Native => Slot.HasValue;
        [JsonIgnore] public IEnumerable<FuelType> Types => Api.GetFuelGroup(Id);

        protected FuelGroup(string id,string kind,ResourceType? slot)
        {
            Rules.Id(id);
            if(kind!="combustible" && kind!="electric" && kind!="inert")throw new ArgumentException("Kind must be combustible, electric or inert");
            Id=id; Kind=kind; Slot=slot;
            displayName=id; defaultUnit=kind=="electric"?"kWh":"L";
            cabinet=kind=="electric"?ResourceType.ElectricCharge:kind=="inert"?ResourceType.Oil:ResourceType.Fuel;
        }

        // ---- Settings. Each setter validates its value. ----
        string displayName, defaultUnit;
        float referenceMJ, pitchPerQuality=.4f, volumePerQuality=.8f;
        float powerPerQuality=.5f, wearPerQuality=1, heatPerQuality=.5f, emissionsPerQuality=1, referenceIgnitionC=250;
        ResourceType cabinet;
        string[] ports=EngineSounds.DefaultPorts;
        bool drainable=true;

        // Shown where a group needs a name, such as logs.
        public string DisplayName { get=>displayName; set=>displayName=string.IsNullOrWhiteSpace(value)?throw new ArgumentException("DisplayName"):value; }
        // Unit given to a FuelType that leaves Unit empty.
        public string DefaultUnit { get=>defaultUnit; set=>defaultUnit=string.IsNullOrWhiteSpace(value)?throw new ArgumentException("DefaultUnit"):value; }
        // Standard energy per unit. Quality compares a type's useful energy with this. 0 means no reference.
        public float ReferenceMJ { get=>referenceMJ; set{ if(!Rules.NonNegative(value))throw new ArgumentException("ReferenceMJ"); referenceMJ=value; Touched(); } }
        // Original terminal a new group's cabinet is copied from.
        public ResourceType CabinetTemplate { get=>cabinet; set{ if(!Rules.Stock.ContainsValue(value))throw new ArgumentException("CabinetTemplate"); cabinet=value; } }
        // Audio ports that count as this group's engine sound. Full IDs, or "component." for all of a component.
        public string[] EngineSoundPorts { get=>ports; set{ if(value==null || value.Any(string.IsNullOrWhiteSpace))throw new ArgumentException("EngineSoundPorts"); ports=value.ToArray(); Touched(); } }
        // Automatic engine sound per unit of quality difference: pitch × (1 + PitchPerQuality·(q−1)), volume × (1 − VolumePerQuality·(q−1)).
        public float PitchPerQuality { get=>pitchPerQuality; set{ if(!(value>=-2 && value<=2))throw new ArgumentException("PitchPerQuality"); pitchPerQuality=value; Touched(); } }
        public float VolumePerQuality { get=>volumePerQuality; set{ if(!(value>=-2 && value<=2))throw new ArgumentException("VolumePerQuality"); volumePerQuality=value; Touched(); } }
        // Automatic engine effects per unit of quality difference k = q−1 (limited to ±0.5):
        // power × (1 + PowerPerQuality·k), wear × (1 − WearPerQuality·k), heat × (1 − HeatPerQuality·k),
        // emissions × (1 − EmissionsPerQuality·k). Fuel use is power divided by the energy ratio.
        public float PowerPerQuality { get=>powerPerQuality; set=>powerPerQuality=PerQuality(value,"PowerPerQuality"); }
        public float WearPerQuality { get=>wearPerQuality; set=>wearPerQuality=PerQuality(value,"WearPerQuality"); }
        public float HeatPerQuality { get=>heatPerQuality; set=>heatPerQuality=PerQuality(value,"HeatPerQuality"); }
        public float EmissionsPerQuality { get=>emissionsPerQuality; set=>emissionsPerQuality=PerQuality(value,"EmissionsPerQuality"); }
        // Ignition temperature of the standard fuel. Starting is ReferenceIgnitionC ÷ the type's IgnitionC. 0 turns it off.
        public float ReferenceIgnitionC { get=>referenceIgnitionC; set{ if(!Rules.NonNegative(value))throw new ArgumentException("ReferenceIgnitionC"); referenceIgnitionC=value; } }
        static float PerQuality(float v,string name)=>v>=-2 && v<=2?v:throw new ArgumentException(name);
        // Terminal label for a native group's standard resource, such as "DIESEL B7". Null keeps the game's label.
        public string StandardName { get=>standardName; set{ if(value!=null && (string.IsNullOrWhiteSpace(value) || value.Length>18))throw new ArgumentException("StandardName"); standardName=value; } }
        string standardName,steamStandardName;
        // Label of the standard resource while a steam locomotive is selected, such as "STEAM CYLINDER OIL". Null uses StandardName.
        public string SteamStandardName { get=>steamStandardName; set{ if(value!=null && (string.IsNullOrWhiteSpace(value) || value.Length>18))throw new ArgumentException("SteamStandardName"); steamStandardName=value; } }
        // The standard resource's label for this vehicle, or null for the game's own label.
        public string StandardNameFor(TrainCar car)=>SteamStandardName!=null && Api.IsSteam(car)?SteamStandardName:StandardName;
        // The icon on top of the group's terminals, for its standard resource and every fuel without an Icon of its own.
        // Null keeps the game's. See TerminalDef.Icon.
        public string Icon { get=>icon; set{ Icons.Check(value,"Group "+Id); icon=value; } }
        string icon;
        [JsonIgnore] internal string Folder;
        // False stops the terminal lever at an empty order, as the game does, instead of draining the tank.
        public bool Drainable { get=>drainable; set=>drainable=value; }
        // How the group's fuels reach a vehicle. Null keeps a native group's own terminals as they are, and gives a
        // new group a hose, or a spout when its unit is kg or t.
        public FuelFeed? Feed { get=>feed; set{ Feeds.Valid(value); feed=value; } }
        FuelFeed? feed;
        // Which hose a new group's terminal uses. Null shares the one already at the service point: the diesel hose, or
        // the charging cable for electric fuels. Any ID gives the group its own pump and hose instead, shared with
        // other groups that name the same ID.
        public string Hose { get=>hose; set{ if(value!=null){ Rules.Id(value); if(Native)throw new ArgumentException("A native group uses its own terminal's hose"); } hose=value; } }
        string hose;

        // ---- Hooks. Override in a subclass to change behaviour for every type in the group. ----

        // Unit price at a terminal whose standard price is stockPrice.
        public virtual float Quote(float stockPrice,FuelType f)=>
            stockPrice<=0?stockPrice:f.StockPriceFactor.HasValue?stockPrice*f.StockPriceFactor.Value:f.Price;
        // Useful energy against the group's standard, times power ratio. 1 is standard.
        public virtual float Quality(FuelType f)=>
            (ReferenceMJ>0 && f.Kind=="combustible"?f.MJPerUnit*f.Efficiency/ReferenceMJ:1)*f.PowerRatio;
        // Automatic engine sound multipliers at full strength, before a type's explicit EngineSound values.
        public virtual (float Pitch,float Volume) EngineSoundEffect(FuelType f)
        {
            if(!EngineSounds.Automatic || Kind!="combustible")return (1,1);
            float k=Math.Max(-.4f,Math.Min(.4f,Quality(f)-1));
            return (Math.Max(.5f,1+PitchPerQuality*k),Math.Max(0,1-VolumePerQuality*k));
        }
        // Automatic engine effects at full strength, before a type's explicit Effects values.
        public virtual EngineEffects EngineEffects(FuelType f)
        {
            if(!FuelEffects.Automatic || Kind!="combustible")return ServiceAPI.EngineEffects.Standard;
            float k=Math.Max(-.5f,Math.Min(.5f,Quality(f)-1));
            float energy=ReferenceMJ>0?Math.Max(.25f,Math.Min(4,f.MJPerUnit*f.Efficiency/ReferenceMJ)):1;
            float power=Math.Max(.25f,Math.Min(3,1+PowerPerQuality*k));
            float starting=ReferenceIgnitionC>0 && f.IgnitionC>0?Math.Max(.25f,Math.Min(4,ReferenceIgnitionC/f.IgnitionC)):1;
            return new EngineEffects(power,Math.Max(.25f,Math.Min(4,power/energy)),Math.Max(0,1-WearPerQuality*k),
                Math.Max(.25f,1-HeatPerQuality*k),starting,Math.Max(0,1-EmissionsPerQuality*k));
        }
        // Terminal label for a selected type.
        public virtual string Label(FuelType f)=>f.Name;
        // Whether a yard's terminals sell this type.
        public virtual bool Sells(FuelType f,string yard)=>
            f.TerminalYards!=null && yard!=null && f.TerminalYards.Contains(yard,StringComparer.OrdinalIgnoreCase);
        // How a type reaches a vehicle. Return FuelFeed.LeverOnly for a fuel that needs no hose or spout. f is null for
        // a native group's standard resource. car is null while a cabinet is being placed. A vehicle's own FeedSpec wins.
        public virtual FuelFeed FuelFeedSetup(FuelType f,TrainCar car)=>
            Feed ?? (Native?FuelFeed.Terminal:Feeds.Default(f?.Unit??DefaultUnit));
        // Extra rules for types in this group. Return a reason to refuse one, or null.
        public virtual string Validate(FuelType f)=>null;

        protected void Touched(){ EngineSounds.Dirty=true; }

        // One fuel in a group. Custom fuels are FuelTypes (or the older Fuel name, which is the same thing).
        // Core structure, fixed once registered: Id, Group, Kind and Circuit. Change the rest directly before
        // registration, and afterwards through Change(), which validates the result and rolls back on failure.
        public class FuelType
        {
            string id,group,kind,circuit;
            [JsonIgnore] internal bool Registered;
            void Core(){ if(Registered)throw new InvalidOperationException("Id, Group, Kind and Circuit are fixed after registration"); }
            public string Id { get=>id; set{ Core(); id=value; } }
            public string Group { get=>group; set{ Core(); group=value; } }
            // combustible, electric or inert. Left empty, it takes the group's kind (combustible without a group).
            public string Kind { get=>kind; set{ Core(); kind=value; } }
            public string Circuit { get=>circuit; set{ Core(); circuit=value; } }

            public string Name, Unit;
            public string[] TerminalYards;
            public float ServiceLife=1;
            public float? StockPriceFactor;
            public float Price, KgPerUnit, MJPerUnit;
            public float PowerRatio=1;
            public float IgnitionC=250, SustainC=150, Efficiency=1, MaxBurnPerSecond=1, AirKgPerUnit=0;
            public LicenseRule Licenses = new LicenseRule();
            public FuelSounds Sounds;
            public EngineSound EngineSound;
            public EngineEffect Effects;
            // Grip and use of a sand grade. Only for the dv.sand group.
            public SandEffect SandEffect;
            // Cabinet template for a new group: Fuel, Oil, Coal, Water, Sand or ElectricCharge. Overrides the group's.
            public string Cabinet;
            // Which locomotives may take it: "Steam", "Diesel" (anything without a firebox) or null for any.
            public string ForEngine;
            // Hose, Spout, LeverOnly or Terminal. Null asks the group. See FuelFeedSetup.
            public FuelFeed? Feed;
            // Share a hose with another new group's terminal, by giving both the same ID. Null asks the group. See FuelGroup.Hose.
            public string Hose;
            // The icon on top of a terminal while this fuel is selected. Null asks the group. See TerminalDef.Icon.
            public string Icon;
            [JsonIgnore] internal string Folder;
            // Null when this vehicle may take the type, otherwise the reason it may not.
            public string RefuseFor(TrainCar car)=>
                ForEngine==null || !car || (ForEngine=="Steam")==Api.IsSteam(car)?null:
                ForEngine=="Steam"?"For steam locomotives":"Not for steam locomotives";

            [JsonIgnore] public FuelGroup GroupInfo => Api.GetGroup(group);
            [JsonIgnore] public bool Dedicated => TerminalYards!=null;
            [JsonIgnore] public bool Combustible => (kind??"combustible")=="combustible";
            public bool OfferedAt(string yard)=>Dedicated && (GroupInfo?.Sells(this,yard) ?? (yard!=null && TerminalYards.Contains(yard,StringComparer.OrdinalIgnoreCase)));

            // ---- Per-type hooks. By default they ask the group. ----
            public virtual float Quote(float stockPrice)=>
                GroupInfo?.Quote(stockPrice,this) ?? (stockPrice<=0?stockPrice:StockPriceFactor.HasValue?stockPrice*StockPriceFactor.Value:Price);
            public virtual float Quality()=>GroupInfo?.Quality(this) ?? PowerRatio;
            public virtual (float Pitch,float Volume) EngineSoundEffect()
            {
                var (p,v)=GroupInfo?.EngineSoundEffect(this) ?? (1f,1f);
                if(EngineSound?.Pitch is float pitch)p=pitch;
                if(EngineSound?.Volume is float volume)v=volume;
                return (p,v);
            }
            // Engine effects at full strength: the group's automatic values, then this type's explicit Effects.
            public virtual EngineEffects EngineEffects()=>
                (GroupInfo?.EngineEffects(this) ?? ServiceAPI.EngineEffects.Standard).With(Effects);
            public virtual string Label()=>GroupInfo?.Label(this) ?? Name;
            // How this fuel reaches a vehicle. car is null while a cabinet is being placed.
            public virtual FuelFeed FuelFeedSetup(TrainCar car)=>Feed ?? GroupInfo?.FuelFeedSetup(this,car) ?? FuelFeed.Terminal;
            [JsonIgnore] public string[] EngineSoundPorts => EngineSound?.Ports ?? GroupInfo?.EngineSoundPorts ?? EngineSounds.DefaultPorts;

            // Apply an edit to a registered (or unregistered) type. The result is checked as at registration;
            // on failure every field returns to its previous value and the exception is rethrown.
            public void Change(Action<FuelType> edit)
            {
                if(edit==null)throw new ArgumentNullException(nameof(edit));
                var before=MemberwiseClone();
                try { edit(this); Check(); }
                catch { Restore(before); throw; }
                if(Registered)Api.OnFuelChanged(this);
            }
            void Restore(object before)
            {
                for(var t=GetType();t!=null && t!=typeof(object);t=t.BaseType)
                    foreach(var f in t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
                        f.SetValue(this,f.GetValue(before));
            }

            internal void Check()
            {
                Rules.Id(Id);
                Sounds?.Check();
                EngineSound?.Check();
                Effects?.Check();
                SandEffect?.Check();
                if(SandEffect!=null && Group!="dv.sand")throw new ArgumentException("SandEffect is for fuels in the dv.sand group");
                Icons.Check(Icon,"Fuel "+Id);
                FuelGroup g=null;
                if (Group!=null)
                {
                    Rules.Id(Group);
                    if (Group.StartsWith("dv.") && !Rules.Stock.ContainsKey(Group)) throw new ArgumentException("Unknown shared slot "+Group);
                    g=Api.GetGroup(Group);
                }
                if(kind==null)kind=g?.Kind??"combustible";
                if(Unit==null && g!=null)Unit=g.DefaultUnit;
                if(g!=null && g.Kind!=kind)throw new ArgumentException(Id+" is "+kind+" but group "+Group+" holds "+g.Kind+" fuels");
                if(Dedicated && (Group==null || TerminalYards.Any(string.IsNullOrWhiteSpace)))
                    throw new ArgumentException("TerminalYards requires a group and valid yard IDs");
                if(Cabinet!=null && (!Enum.TryParse<ResourceType>(Cabinet,out var slot) || !Rules.Stock.ContainsValue(slot)))
                    throw new ArgumentException("Cabinet must be Fuel, Oil, Coal, Water, Sand or ElectricCharge");
                Feeds.Valid(Feed);
                if(Hose!=null)
                {
                    Rules.Id(Hose);
                    if(Group==null || g?.Native==true)throw new ArgumentException("Hose is for fuels in a new group. A native group uses its own terminal's hose");
                }
                if(!Rules.ValidLife(ServiceLife))throw new ArgumentException("ServiceLife must be 0.1 to 4");
                if(ForEngine!=null && ForEngine!="Steam" && ForEngine!="Diesel")throw new ArgumentException("ForEngine must be Steam, Diesel or left out");
                if(Circuit!=null)
                {
                    Rules.Id(Circuit);
                    if(kind!="inert" || Group!="dv.oil" || Unit!="L" || MJPerUnit!=0)
                        throw new ArgumentException("Separate fluid circuits require inert dv.oil grades in litres with zero energy");
                }
                if(StockPriceFactor.HasValue && !Rules.Positive(StockPriceFactor.Value))throw new ArgumentException("Invalid stock price factor");
                if ((kind!="combustible" && kind!="electric" && kind!="inert") || (Combustible && !Rules.Positive(MJPerUnit)) || !Rules.Positive(PowerRatio)) throw new ArgumentException("Invalid fuel kind, energy or power ratio");
                if (Id.StartsWith("dv.",StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(Name)
                    || string.IsNullOrWhiteSpace(Unit) || !Rules.Positive(Price) ||
                    !Rules.NonNegative(KgPerUnit) || !Rules.NonNegative(MJPerUnit)
                    || !Rules.Finite(IgnitionC) || !Rules.Finite(SustainC) || SustainC>IgnitionC
                    || !Rules.Positive(Efficiency) || Efficiency>1 || !Rules.Positive(MaxBurnPerSecond)
                    || !Rules.NonNegative(AirKgPerUnit))
                    throw new ArgumentException("Invalid fuel or reserved dv. prefix: "+Id);
                Licenses.Check();
                var refused=g?.Validate(this);
                if(refused!=null)throw new ArgumentException(Id+": "+refused);
            }
        }
    }

    // The older name for FuelGroup.FuelType. Existing mods and JSON packs keep working unchanged.
    public class Fuel : FuelGroup.FuelType { }

    // The game's own resources. Their core is fixed; their settings and a mod's changes to them are not.
    public sealed class DieselGroup : FuelGroup
    {
        internal DieselGroup():base("dv.diesel","combustible",ResourceType.Fuel)
        { DisplayName="Diesel"; DefaultUnit="L"; ReferenceMJ=36; CabinetTemplate=ResourceType.Fuel;
          EngineSoundPorts=new[]{"de.RPM_NORMALIZED","de.FUEL_CONSUMPTION_NORMALIZED"}; }
    }
    public sealed class CoalGroup : FuelGroup
    {
        internal CoalGroup():base("dv.coal","combustible",ResourceType.Coal)
        { DisplayName="Coal"; DefaultUnit="kg"; ReferenceMJ=32; CabinetTemplate=ResourceType.Coal; ReferenceIgnitionC=0;
          EngineSoundPorts=new[]{"firebox.COMBUSTION_RATE_NORMALIZED","exhaust.AIR_FLOW"}; }
    }
    public sealed class OilGroup : FuelGroup
    {
        internal OilGroup():base("dv.oil","inert",ResourceType.Oil){ DisplayName="Oil"; DefaultUnit="L"; CabinetTemplate=ResourceType.Oil; }
    }
    // Electric charge: the charging cable terminal and the vehicles' native batteries.
    public sealed class ChargeGroup : FuelGroup
    {
        internal ChargeGroup():base("dv.charge","electric",ResourceType.ElectricCharge){ DisplayName="Charge"; DefaultUnit="kWh"; CabinetTemplate=ResourceType.ElectricCharge; }
    }
    public sealed class WaterGroup : FuelGroup
    {
        internal WaterGroup():base("dv.water","inert",ResourceType.Water){ DisplayName="Water"; DefaultUnit="L"; CabinetTemplate=ResourceType.Water; Drainable=false; }
    }
    public sealed class SandGroup : FuelGroup
    {
        internal SandGroup():base("dv.sand","inert",ResourceType.Sand){ DisplayName="Sand"; DefaultUnit="kg"; CabinetTemplate=ResourceType.Sand; Drainable=false; }
    }
    // A new group, such as fuel oil. Derive from it to override hooks, or register an instance to change settings.
    public class CustomGroup : FuelGroup
    {
        [JsonConstructor]
        public CustomGroup(string id,string kind="combustible"):base(id,kind,null)
        {
            if(id.StartsWith("dv.",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("The dv. prefix is reserved");
        }
    }

    public static partial class Api
    {
        static readonly Dictionary<string,FuelGroup> Groups=new FuelGroup[]{
            new DieselGroup(),new CoalGroup(),new OilGroup(),new ChargeGroup(),new WaterGroup(),new SandGroup()}
            .ToDictionary(g=>g.Id,StringComparer.Ordinal);
        public static FuelGroup GetGroup(string id)=>id!=null && Groups.TryGetValue(id,out var g)?g:null;
        public static IEnumerable<FuelGroup> FuelGroups => Groups.Values;
        // Register a new group before its fuels, to choose its kind, settings or a subclass with its own hooks.
        // A group that is not registered is created as a CustomGroup by its first fuel, with that fuel's kind.
        public static void RegisterFuelGroup(FuelGroup g)
        {
            if(g==null)throw new ArgumentNullException(nameof(g));
            if(g.Native || Groups.ContainsKey(g.Id))throw new ArgumentException("Fuel group "+g.Id+" already exists");
            Groups.Add(g.Id,g);
        }
        internal static FuelGroup EnsureGroup(FuelGroup.FuelType f)
        {
            if(f.Group==null)return null;
            if(!Groups.TryGetValue(f.Group,out var g))Groups.Add(f.Group,g=new CustomGroup(f.Group,f.Kind??"combustible"));
            return g;
        }
        // Raised after a registered fuel type changes through FuelType.Change.
        public static event Action<FuelGroup.FuelType> FuelChanged;
        internal static void OnFuelChanged(FuelGroup.FuelType f)
        {
            Main.ForFuel(f);
            EngineSounds.Dirty=true;   // Its icon was marked by Check.
            if(FuelChanged==null)return;
            foreach(Action<FuelGroup.FuelType> h in FuelChanged.GetInvocationList())
                try { h(f); } catch(Exception e){ Main.WarnOnce(e.ToString()); }
        }
    }
}
