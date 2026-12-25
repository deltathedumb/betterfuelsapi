using System;
using System.Collections.Generic;
using System.Linq;
using DV.ThingTypes;
using HarmonyLib;
using UnityEngine;
using System.Runtime.CompilerServices;

namespace ServiceAPI
{
    // For other mods. Call on the main thread, normally from your mod's Load. Stops appear when a save loads, or at once
    // if one is running. A mod without code can ship ServiceTerminals.json in its folder instead.
    public static partial class Api
    {
        static readonly Dictionary<string,TerminalDef> terminals=new Dictionary<string,TerminalDef>(StringComparer.Ordinal);
        static readonly Dictionary<string,TerminalSetDef> groups=new Dictionary<string,TerminalSetDef>(StringComparer.Ordinal);
        static readonly Dictionary<string,StopDef> stops=new Dictionary<string,StopDef>(StringComparer.Ordinal);
        public static IEnumerable<TerminalDef> TerminalDefs=>terminals.Values;
        public static IEnumerable<TerminalSetDef> TerminalSets=>groups.Values;
        // Stops registered by mods. Those the player built with the comms radio are in LiveStops only.
        public static IEnumerable<StopDef> StopDefs=>stops.Values;
        public static IEnumerable<LiveStop> LiveStops=>World.Live.Values;
        public static TerminalDef GetTerminal(string id)=>id!=null && terminals.TryGetValue(id,out var t)?t:null;
        public static TerminalSetDef GetTerminalSet(string id)=>id!=null && groups.TryGetValue(id,out var g)?g:null;
        public static LiveStop GetLiveStop(string id)=>id!=null && World.Live.TryGetValue(id,out var s)?s:null;
        internal static TerminalDef BuiltIn(ResourceType type)=>terminals.Values.FirstOrDefault(t=>t.Type==type && t.Id.IndexOf('.')<0);
        // The built stop a service station belongs to, or null for the game's own.
        public static LiveStop GetStopOf(PitStopStation station)=>station?station.GetComponentsInParent<BuiltStop>(true).Select(b=>b.Live).FirstOrDefault(l=>l!=null):null;
        // Raised after a stop is built, player-built ones included, and before one is taken down.
        public static event Action<LiveStop> StopBuilt, StopRemoved;
        // Raised after a terminal's knob, or your code, chose another of its Options.
        public static event Action<BuiltTerminal> OptionChanged;

        // ---- Licenses ----
        // general:ID and job:ID, the game's or added by a mod such as DV Custom Licenses, or custom:ID.
        public static bool HasLicense(string key)=>Licenses.Has(key);
        // The name the player knows it by.
        public static string LicenseName(string key)=>Licenses.NameOf(key);
        // Add a custom:ID that is yours to decide, with a name to show.
        public static void RegisterLicense(string id,Func<bool> owned,string name=null)=>Licenses.Register(id,owned,name);

        // ---- Pieces for other mods ----
        // Whether the game's service stops have loaded, so that there is something to copy. False in the main menu.
        public static bool Ready=>Templates.Ready;
        // Give a terminal, on a built stop or one of the game's, a DieselOutlet or PowerOutlet of its own, where the game puts
        // it beside its own terminals: about a metre to the right for diesel, to the left for power.
        public static GameObject AddOutlet(LocoResourceModule terminal,string outlet)
        {
            var made=Components.Equip(terminal?terminal:throw new ArgumentNullException(nameof(terminal)),outlet);
            Components.Spawn(made); return made;
        }
        // The hose outlet of a terminal, with its pump or box, or null.
        public static Transform GetOutlet(LocoResourceModule terminal)=>terminal?Builder.HoseOf(terminal):null;
        // How far an outlet reaches to the left (negative) and right of the middle of its terminal.
        public static void GetOutletReach(string outlet,out float left,out float right)=>Builder.OutletReach(outlet,out left,out right);
        // Stops with an oil terminal have a tank selector while this is on. Whoever turns it on fills them: see TankSelector.
        public static bool UseTankSelectors { get=>Rules.TankSelectors; set=>Rules.TankSelectors=value; }
        // A tank selector for a station that is not a built stop, facing the way the game's selectors face, switched on.
        public static TankSelector CreateTankSelector(PitStopStation station,Transform parent,Vector3 position,Quaternion rotation)
        {
            if(!Templates.Ready)throw new InvalidOperationException("The game's service stops have not loaded yet");
            var made=Components.MakeTankSelector(station,parent);
            made.Root.transform.SetPositionAndRotation(position,rotation);
            made.Root.SetActive(true); Components.Spawn(made.Root);
            return made;
        }

        // ---- A knob beside the lever, on any terminal ----
        // Works on built stops and on the game's own, once the station is active. turned gets 1 or -1 for each notch.
        // Throws when the terminal has a knob already or has no lever or label to put it beside.
        public static TerminalKnob AddKnob(LocoResourceModule terminal,PitStop pit,Action<int> turned)=>
            Knobs.Add(terminal?terminal:throw new ArgumentNullException(nameof(terminal)),pit,turned??throw new ArgumentNullException(nameof(turned)));
        // The knob beside a terminal's lever, or null.
        public static TerminalKnob GetKnob(LocoResourceModule terminal)=>Knobs.Of(terminal);
        // For mods that copy the game's terminals themselves, after the copy is made and before it is switched on:
        // take out knobs that came along, and give each copied control a hover zone of its own.
        public static void RemoveCopiedKnobs(GameObject copy)=>Knobs.Strip(copy);
        public static void OwnHoverZones(GameObject copy,Transform original)=>Knobs.OwnHoverZones(copy,original);

        // assetFolder is your mod's folder, for an Icon that is a file.
        public static void RegisterTerminal(TerminalDef t,string assetFolder=null)
        {
            (t??throw new ArgumentNullException(nameof(t))).Check();
            t.Folder=assetFolder??t.Folder;
            if(terminals.ContainsKey(t.Id) || groups.ContainsKey(t.Id))throw new ArgumentException("Terminal or set "+t.Id+" already exists");
            terminals.Add(t.Id,t);
        }
        public static void RegisterTerminalSet(TerminalSetDef g)
        {
            (g??throw new ArgumentNullException(nameof(g))).Check();
            if(terminals.ContainsKey(g.Id) || groups.ContainsKey(g.Id))throw new ArgumentException("Terminal or set "+g.Id+" already exists");
            var types=new HashSet<ResourceType>();
            foreach(var id in g.Terminals)
                if(!types.Add((GetTerminal(id)??throw new ArgumentException("Set "+g.Id+": unknown terminal "+id)).Type))throw new ArgumentException("Set "+g.Id+" has two terminals for "+GetTerminal(id).Resource);
            groups.Add(g.Id,g);
        }
        public static void RegisterStop(StopDef s)
        {
            (s??throw new ArgumentNullException(nameof(s))).Check();
            if(stops.ContainsKey(s.Id))throw new ArgumentException("Stop "+s.Id+" already exists");
            var own=s.Copy();
            own.Complete(GetTerminal,GetTerminalSet);
            stops.Add(s.Id,own);
        }
        // Take a registered stop away again.
        public static bool RemoveStop(string id)
        {
            if(id==null || !stops.Remove(id))return false;
            World.Remove(id); return true;
        }
        // Everything in the text is checked before any of it is added.
        public static void RegisterStops(string json,string assetFolder=null)=>Install(StopPack.Parse(json),assetFolder);
        internal static void Install(StopPack p,string folder=null)
        {
            var newTerminals=p.Terminals.ToDictionary(t=>t.Id); var newSets=p.Sets.ToDictionary(g=>g.Id);
            foreach(var id in newTerminals.Keys.Concat(newSets.Keys))
                if(terminals.ContainsKey(id) || groups.ContainsKey(id))throw new ArgumentException("Terminal or set "+id+" already exists");
            foreach(var s in p.Stops)
            {
                if(stops.ContainsKey(s.Id) || p.Stops.Count(x=>x.Id==s.Id)>1)throw new ArgumentException("Stop "+s.Id+" already exists");
                s.Copy().Complete(id=>GetTerminal(id)??(newTerminals.TryGetValue(id,out var t)?t:null),id=>GetTerminalSet(id)??(newSets.TryGetValue(id,out var g)?g:null));
            }
            foreach(var t in p.Terminals)RegisterTerminal(t,folder);
            foreach(var g in p.Sets)RegisterTerminalSet(g);
            foreach(var s in p.Stops)RegisterStop(s);
        }
        internal static void RaiseBuilt(LiveStop s)=>Raise(StopBuilt,s);
        internal static void RaiseRemoved(LiveStop s)=>Raise(StopRemoved,s);
        internal static void RaiseChosen(BuiltTerminal t)=>Raise(OptionChanged,t);
        static void Raise<T>(Action<T> e,T s)
        {
            if(e==null)return;
            foreach(Action<T> h in e.GetInvocationList())
                try { h(s); } catch(Exception x){ Main.WarnOnce(x.ToString()); }
        }

        internal static void RegisterBuiltIn()
        {
            void T(string id,string name,ResourceType r,string section,float price)=>RegisterTerminal(new TerminalDef{Id=id,Name=name,Resource=r.ToString(),Section=section,Price=price});
            T("body","BODY REPAIR",ResourceType.Car_DMG,"repairs",10000);
            T("wheels","WHEEL REPAIR",ResourceType.Wheels_DMG,"repairs",10000);
            T("mechanical","MECHANICAL REPAIR",ResourceType.MechanicalPowertrain_DMG,"repairs",12000);
            T("electrical","ELECTRICAL REPAIR",ResourceType.ElectricalPowertrain_DMG,"repairs",12000);
            T("sand","SAND",ResourceType.Sand,"repairs",5000);
            T("oil","OIL",ResourceType.Oil,"fuels",7500);
            T("diesel","DIESEL",ResourceType.Fuel,"fuels",15000);
            T("charger","CHARGER",ResourceType.ElectricCharge,"fuels",20000);
            T("water","WATER TOWER",ResourceType.Water,"fuels",30000);
            T("coal","COAL TOWER",ResourceType.Coal,"fuels",45000);
            RegisterTerminalSet(new TerminalSetDef{Id="repairs",Name="ALL REPAIRS",Terminals=new[]{"electrical","mechanical","wheels","body"}});
            RegisterTerminalSet(new TerminalSetDef{Id="diesel-service",Name="DIESEL SERVICE",Terminals=new[]{"sand","oil","diesel"}});
            RegisterTerminalSet(new TerminalSetDef{Id="steam-service",Name="STEAM SERVICE",Terminals=new[]{"sand","oil","water","coal"}});
        }
    }

    // A terminal's own price and name, and those of its chosen option.
    internal static class Prices
    {
        sealed class Own { internal BuiltTerminal Of; internal float Asked=LocoResourceModule.UNKNOWN_PRICE; }
        static readonly ConditionalWeakTable<LocoResourceModule,Own> own=new ConditionalWeakTable<LocoResourceModule,Own>();
        internal static void Set(BuiltTerminal b)
        {
            if(b.Terminal.PriceMultiplier!=1 || Label(b)!=null)own.Add(b.Module,new Own{Of=b});
        }
        internal static float Factor(BuiltTerminal b)=>b.Terminal.PriceMultiplier*(b.Option?.PriceMultiplier??1);
        internal static string Label(BuiltTerminal b)=>b.Option?.Name??b.Terminal.Label;
        // Put the price and name on the screen again after a change.
        internal static void Show(BuiltTerminal b)
        {
            if(own.TryGetValue(b.Module,out var o))b.Module.UpdateResourcePricePerUnit(b.Module.Data.car,o.Asked);
        }
        // The game's own price, before any mod has changed it.
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourcePricePerUnit")]
        internal static class Asked
        {
            [HarmonyPriority(Priority.First+1)]
            static void Prefix(LocoResourceModule __instance,float __1){ if(own.TryGetValue(__instance,out var o))o.Asked=__1; }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourcePricePerUnit")]
        internal static class Price
        {
            static void Prefix(LocoResourceModule __instance,ref float __1)
            { if(__1>0 && own.TryGetValue(__instance,out var o))__1*=Factor(o.Of); }
            [HarmonyPriority(Priority.Last)]
            static void Postfix(LocoResourceModule __instance)
            {
                if(!own.TryGetValue(__instance,out var o) || !(Label(o.Of) is string label))return;
                __instance.resourceTypeText.text=label; __instance.Data.resourceName=label;
            }
        }
    }
}
