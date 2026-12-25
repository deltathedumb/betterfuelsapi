using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DV.ThingTypes;
using Newtonsoft.Json;

namespace ServiceAPI
{
    // One position of a terminal's selector knob.
    public sealed class TerminalOption
    {
        public string Id;
        // Shown on the terminal's screen in place of the resource name. Up to 18 characters.
        public string Name;
        // On top of the terminal's own multiplier.
        public float PriceMultiplier=1;
        // The icon on top of the terminal while it is chosen, or null for the terminal's. See TerminalDef.Icon.
        public string Icon;
        // Licenses needed to choose it, or null.
        public LicenseRule Licenses;
    }

    // One lever cabinet: what it sells or repairs, and what it costs to add with the comms radio.
    public sealed class TerminalDef
    {
        public string Id, Name;
        // Fuel, Oil, Sand, Water, Coal, ElectricCharge, Car_DMG, Wheels_DMG, MechanicalPowertrain_DMG or
        // ElectricalPowertrain_DMG. The terminal is a copy of the game's own for that resource.
        public string Resource;
        // How it fills the vehicle: DieselOutlet, PowerOutlet, CoalTower, WaterTower, or None for the lever alone. The outlet
        // is the terminal's own. Null takes what the game gives this resource.
        public string Spout;
        // What it belongs with. Any text; the built-in ones are repairs and fuels. A StopLayout can use it to space them.
        public string Section="fuels";
        // Price to add it with the comms radio, before the difficulty. The player can change it in the settings.
        public float Price;
        // Multiplies the game's price for the resource at this terminal.
        public float PriceMultiplier=1;
        // Replaces the resource name on the terminal's screen. Up to 18 characters, or null.
        public string Label;
        // The icon on top: one of the game's (body, wheels, mechanical, electrical, sand, oil, diesel, charger, water, coal),
        // a .png or .jpg in the mod's folder, or an ID from Api.RegisterIcon. Null keeps the game's for the resource.
        public string Icon;
        // Licenses needed to fill up here, and to build it with the comms radio, or null.
        public LicenseRule Licenses;
        // Two or more choices put a selector knob beside the lever. The first is chosen to begin with.
        public TerminalOption[] Options;
        // Says why an option can't be chosen right now, or null when it can. For licenses and the like.
        [JsonIgnore] public Func<BuiltTerminal,TerminalOption,string> Refuse;
        // Called on every new copy, before it is switched on.
        [JsonIgnore] public Action<BuiltTerminal> Built;

        [JsonIgnore] internal ResourceType Type;
        [JsonIgnore] internal string Folder;
        internal string Outlet=>Spout??Components.SpoutOf(Type);
        internal bool HasOutlet=>Outlet!=Components.None;
        internal bool IsTower=>Components.IsTower(Outlet);
        internal void Check()
        {
            Rules.Id(Id);
            if(string.IsNullOrWhiteSpace(Name) || Name.Length>24)throw new ArgumentException("Terminal "+Id+" needs a Name of up to 24 characters");
            if(Label!=null && (string.IsNullOrWhiteSpace(Label) || Label.Length>18))throw new ArgumentException("Terminal "+Id+": Label is limited to 18 characters");
            if(!Enum.TryParse(Resource,out Type) || !Rules.Resources.Contains(Type))throw new ArgumentException("Terminal "+Id+": Resource must be one of "+string.Join(", ",Rules.Resources));
            Icons.Check(Icon,"Terminal "+Id);
            Licenses?.Check("Terminal "+Id);
            if(Spout!=null)
            {
                if(!Components.Spouts.Contains(Spout))throw new ArgumentException("Terminal "+Id+": Spout must be one of "+string.Join(", ",Components.Spouts));
                if((IsTower || Spout==Components.PowerOutlet) && Spout!=Components.SpoutOf(Type))throw new ArgumentException("Terminal "+Id+": a "+Spout+" can't fill "+Resource);
            }
            if(string.IsNullOrWhiteSpace(Section))throw new ArgumentException("Terminal "+Id+" needs a Section");
            if(Options!=null)
            {
                if(Options.Length<2 || Options.Any(o=>o==null))throw new ArgumentException("Terminal "+Id+": Options needs two or more choices");
                if(Label!=null)throw new ArgumentException("Terminal "+Id+": the Options have names, so leave out Label");
                foreach(var o in Options)
                {
                    Rules.Id(o.Id);
                    if(string.IsNullOrWhiteSpace(o.Name) || o.Name.Length>18)throw new ArgumentException("Terminal "+Id+": option "+o.Id+" needs a Name of up to 18 characters");
                    Icons.Check(o.Icon,"Terminal "+Id+" option "+o.Id);
                    o.Licenses?.Check("Terminal "+Id+" option "+o.Id);
                    if(!Rules.Positive(o.PriceMultiplier))throw new ArgumentException("Terminal "+Id+": check PriceMultiplier of option "+o.Id);
                }
                if(Options.Select(o=>o.Id).Distinct().Count()!=Options.Length)throw new ArgumentException("Terminal "+Id+" has two options with one Id");
            }
            if(!Rules.NonNegative(Price) || !Rules.Positive(PriceMultiplier))throw new ArgumentException("Terminal "+Id+": check Price and PriceMultiplier");
        }
    }

    // A named list of terminals, to use wherever a terminal ID fits and to buy in one go.
    public sealed class TerminalSetDef
    {
        public string Id, Name;
        public string[] Terminals=Array.Empty<string>();
        internal void Check()
        {
            Rules.Id(Id);
            if(string.IsNullOrWhiteSpace(Name) || Name.Length>24)throw new ArgumentException("Set "+Id+" needs a Name of up to 24 characters");
            if(Terminals==null || Terminals.Length==0)throw new ArgumentException("Set "+Id+" has no Terminals");
        }
    }

    // One free-standing piece of a service stop. Its place is relative to the pit trigger and is not tied to the track.
    public sealed class PartDef
    {
        public const string Selector=Components.LocoSelector, Register=Components.CashRegister, Tanks=Components.TankSelector, Group="Group", Outlet="Outlet";
        public string Kind;
        // Group: the terminals in it, from the player's left to right.
        public List<string> Terminals;
        // Outlet: the terminal it belongs to. A diesel pump, a charger box, or a coal or water tower.
        public string For;
        // Outlet: which of the game's towers it looks like: CoalServiceStation01 or 02, WaterServiceStation01 or 02. Null takes any.
        public string Model;
        // Metres from the pit trigger: right of the track, up, and along the track. Null lines it up automatically.
        public float[] At;
        // Degrees clockwise from facing along the track.
        public float Turn;
        [JsonIgnore] public bool Automatic=>At==null;
        internal PartDef Copy()=>new PartDef{Kind=Kind,Terminals=Terminals?.ToList(),For=For,Model=Model,At=At?.ToArray(),Turn=Turn};
        public bool ShouldSerializeTerminals()=>Terminals!=null;
        public bool ShouldSerializeFor()=>For!=null;
        public bool ShouldSerializeModel()=>Model!=null;
        public bool ShouldSerializeAt()=>At!=null;
        public bool ShouldSerializeTurn()=>At!=null;
    }

    // A service stop: a pit trigger on a track, and the parts around it.
    public sealed class StopDef
    {
        public string Id, Name;
        // The pit trigger, always on a track. Track is its name, Distance is metres from its start. Position is the
        // same point in world coordinates: it picks the right track when names repeat, and finds the spot if a track changes.
        public string Track;
        public double Distance;
        public float[] Position;
        // Which side of the track automatic parts stand on, looking along it.
        public string Side="Right";
        // Height of automatic parts against the rails. Null uses the height of the game's own stops.
        public float? Ground;
        // The striped plate on the track, as at the game's own stops: Grate, Solid or None.
        public string Plate=Grate;
        internal const string Grate="Grate",Solid="Solid",NoPlate="None";
        // To take the place of one of the game's own stops: the world position of its pit trigger. That stop is put away
        // for as long as this one is there.
        public float[] Replaces;
        // Licenses needed to use any terminal of this stop, or null.
        public LicenseRule Licenses;
        // Short form: terminals and groups in one row. Parts is the full form and wins when both are given.
        public string[] Terminals;
        public List<PartDef> Parts;
        [JsonIgnore] public bool PlayerBuilt { get; internal set; }
        public bool ShouldSerializeTerminals()=>Terminals!=null;
        public bool ShouldSerializePlate()=>Plate!=Grate;
        public bool ShouldSerializeLicenses()=>Licenses!=null;
        public bool ShouldSerializeReplaces()=>Replaces!=null;
        internal bool Left=>Side=="Left";

        internal void Check()
        {
            Rules.Id(Id);
            if(Name!=null && Name.Length>30)throw new ArgumentException("Stop "+Id+": Name is limited to 30 characters");
            if(string.IsNullOrEmpty(Track) && Position==null)throw new ArgumentException("Stop "+Id+" needs a Track or a Position");
            if(!(Distance>=0) || double.IsInfinity(Distance))throw new ArgumentException("Stop "+Id+": check Distance");
            if(Position!=null)Rules.Vector(Position,"Stop "+Id+" Position");
            if(Ground.HasValue && !Rules.Finite(Ground.Value))throw new ArgumentException("Stop "+Id+": check Ground");
            if(Side!="Left" && Side!="Right")throw new ArgumentException("Stop "+Id+": Side must be Left or Right");
            if(Plate!=Grate && Plate!=Solid && Plate!=NoPlate)throw new ArgumentException("Stop "+Id+": Plate must be Grate, Solid or None");
            Licenses?.Check("Stop "+Id);
            if(Replaces!=null)Rules.Vector(Replaces,"Stop "+Id+" Replaces");
            foreach(var p in Parts??new List<PartDef>())
            {
                // Names from the first builds.
                if(p?.Kind=="Selector")p.Kind=PartDef.Selector; else if(p?.Kind=="Register")p.Kind=PartDef.Register;
                if(p==null || !new[]{PartDef.Selector,PartDef.Register,PartDef.Tanks,PartDef.Group,PartDef.Outlet}.Contains(p.Kind))throw new ArgumentException("Stop "+Id+": a part's Kind must be LocoSelector, CashRegister, TankSelector, Group or Outlet");
                if(p.At!=null)Rules.Vector(p.At,"Stop "+Id+" "+p.Kind+" At");
                if(!Rules.Finite(p.Turn))throw new ArgumentException("Stop "+Id+": check Turn");
                if(p.Model!=null && p.Kind!=PartDef.Outlet)throw new ArgumentException("Stop "+Id+": only an Outlet has a Model");
                if(p.Kind==PartDef.Outlet && p.For==null)throw new ArgumentException("Stop "+Id+": an Outlet needs For");
            }
        }
        internal StopDef Copy()=>new StopDef{Id=Id,Name=Name,Track=Track,Distance=Distance,Position=Position?.ToArray(),Side=Side,Ground=Ground,Plate=Plate,Replaces=Replaces?.ToArray(),Licenses=Licenses?.Copy(),
            Terminals=Terminals?.ToArray(),Parts=Parts?.Select(p=>p.Copy()).ToList(),PlayerBuilt=PlayerBuilt};

        internal IEnumerable<string> AllTerminals=>Parts.Where(p=>p.Kind==PartDef.Group).SelectMany(p=>p.Terminals);

        // Make the parts list whole: one selector, one register, groups opened up, and an outlet for each terminal that needs one.
        internal void Complete(Func<string,TerminalDef> terminal,Func<string,TerminalSetDef> group)
        {
            if(Parts==null)Parts=new List<PartDef>{new PartDef{Kind=PartDef.Group,Terminals=(Terminals??Array.Empty<string>()).ToList()}};
            Terminals=null;
            foreach(var kind in new[]{PartDef.Register,PartDef.Selector})
            {
                int n=Parts.Count(p=>p.Kind==kind);
                if(n>1)throw new ArgumentException("Stop "+Id+" has more than one "+kind);
                if(n==0)Parts.Insert(0,new PartDef{Kind=kind});
            }
            if(Parts.Count(p=>p.Kind==PartDef.Tanks)>1)throw new ArgumentException("Stop "+Id+" has more than one "+PartDef.Tanks);
            var used=new HashSet<ResourceType>();
            foreach(var p in Parts.Where(p=>p.Kind==PartDef.Group))
            {
                p.Terminals=(p.Terminals??new List<string>()).SelectMany(id=>group(id)?.Terminals??new[]{id}).ToList();
                foreach(var id in p.Terminals)
                {
                    var t=terminal(id)??throw new ArgumentException("Stop "+Id+": unknown terminal "+id);
                    if(!used.Add(t.Type))throw new ArgumentException("Stop "+Id+" has two terminals for "+t.Resource);
                }
            }
            Parts.RemoveAll(p=>p.Kind==PartDef.Group && p.Terminals.Count==0);
            var here=AllTerminals.ToList();
            // The tank selector is for the oil terminal, and only while a mod gives it something to choose.
            bool tanks=Rules.TankSelectors && here.Any(id=>terminal(id).Type==ResourceType.Oil);
            if(!tanks)Parts.RemoveAll(p=>p.Kind==PartDef.Tanks);
            else if(Parts.All(p=>p.Kind!=PartDef.Tanks))Parts.Insert(Parts.FindIndex(p=>p.Kind==PartDef.Selector)+1,new PartDef{Kind=PartDef.Tanks});
            Parts.RemoveAll(p=>p.Kind==PartDef.Outlet && (!here.Contains(p.For) || !terminal(p.For).HasOutlet));
            foreach(var id in here)
            {
                if(!terminal(id).HasOutlet)continue;
                int n=Parts.Count(p=>p.Kind==PartDef.Outlet && p.For==id);
                if(n>1)throw new ArgumentException("Stop "+Id+" has two outlets for "+id);
                if(n==0)Parts.Add(new PartDef{Kind=PartDef.Outlet,For=id});
            }
        }
    }

    // A file of definitions. Mods ship one named ServiceTerminals.json, or pass the text to Api.RegisterStops.
    public sealed class StopPack
    {
        public TerminalDef[] Terminals=Array.Empty<TerminalDef>();
        public TerminalSetDef[] Sets=Array.Empty<TerminalSetDef>();
        public StopDef[] Stops=Array.Empty<StopDef>();
        public static StopPack Parse(string json)
        {
            var pack=JsonConvert.DeserializeObject<StopPack>(json,new JsonSerializerSettings{
                MissingMemberHandling=MissingMemberHandling.Error,TypeNameHandling=TypeNameHandling.None,MaxDepth=16,CheckAdditionalContent=true})
                ??throw new ArgumentException("Empty pack");
            foreach(var t in pack.Terminals)t.Check();
            foreach(var g in pack.Sets)g.Check();
            foreach(var s in pack.Stops)s.Check();
            return pack;
        }
    }
}
