using FuelType = ServiceAPI.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityModManagerNet;
using UnityEngine;
using HarmonyLib;

[assembly:System.Reflection.AssemblyVersion("0.3.0.0")]
[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("Tests")]
namespace ServiceAPI
{
    public static class Main
    {
        // The two mods this one replaces. Loaded next to it, they would do everything a second time.
        static readonly string[] Replaced={"BetterFuelsApi","ServiceTerminalApi"};
        internal const string StopFile="ServiceTerminals.json";
        internal static StopSettings Settings=new StopSettings();
        static UnityModManager.ModEntry mod;
        static readonly HashSet<string> warnings=new HashSet<string>();
        static readonly HashSet<string> active=new HashSet<string>();
        static readonly HashSet<string> read=new HashSet<string>();
        static readonly Queue<UnityModManager.ModEntry> packs=new Queue<UnityModManager.ModEntry>();
        static float nextFuels,nextRadio;
        internal static void Log(string message)=>mod?.Logger?.Log(message);
        internal static void Warn(string message)=>mod?.Logger?.Warning(message);
        internal static void WarnOnce(string message){ if(warnings.Add(message))Warn(message); }
        internal static void Error(string message)=>mod?.Logger?.Error(message);
        internal static void SaveSettings(){ if(mod!=null)Settings.Save(mod); }

        // Alone, this mod adds only what is on its settings page: the terminal builder, off until it is ticked. Fuels change
        // nothing until a mod registers one, or a Custom Car Loader car mod ships a BetterFuels.json.
        public static bool Load(UnityModManager.ModEntry entry)
        {
            mod=entry??throw new ArgumentNullException(nameof(entry));
            var old=Replaced.Where(id=>UnityModManager.modEntries.Any(m=>m.Info.Id==id && m.Enabled)).ToArray();
            if(old.Length>0)
            {
                Error("Not loaded: ServiceAPI replaces "+string.Join(" and ",old)+". Remove "+(old.Length>1?"those folders":"that folder")+" from Mods and start the game again.");
                return false;
            }
            LoadStops(entry);
            LoadFuels();
            entry.OnGUI=SettingsPage.Draw;
            entry.OnSaveGUI=m=>Settings.Save(m);
            entry.OnUpdate=Update;
            return true;
        }
        static void Update(UnityModManager.ModEntry entry,float dt)
        {
            try { UpdateStops(); } catch(Exception e){ WarnOnce(e.ToString()); }
            if(ticking)UpdateFuels();
        }

        // ---- Service stops ----
        static void LoadStops(UnityModManager.ModEntry entry)
        {
            Settings=UnityModManager.ModSettings.Load<StopSettings>(entry)??new StopSettings();
            Api.RegisterBuiltIn();
            var h=new Harmony(entry.Info.Id);
            foreach(var t in new[]{typeof(Stations.Woke),typeof(Templates.Capture),typeof(Prices.Asked),typeof(Prices.Price),typeof(Icons.Follow),typeof(ServiceAPI.Knobs.Screen),typeof(Licenses.Order),typeof(Licenses.Screen),typeof(World.Write),typeof(RadioMode.Inject)})h.CreateClassProcessor(t).Patch();
            // If the difficulty screen cannot be extended, every difficulty keeps its default cost.
            try { foreach(var t in new[]{typeof(DifficultyRow.Create),typeof(DifficultyRow.Refresh),typeof(DifficultyRow.Lock)})h.CreateClassProcessor(t).Patch(); }
            catch(Exception e){ WarnOnce("The difficulty screen was not extended: "+e.Message); }
            foreach(var m in UnityModManager.modEntries)packs.Enqueue(m);
            UnityModManager.toggleModsListen+=(m,on)=>{ if(on)packs.Enqueue(m); };
        }
        static void UpdateStops()
        {
            StopFiles(); World.Tick(); Icons.Tick();
            if(Time.realtimeSinceStartup<nextRadio)return;
            nextRadio=Time.realtimeSinceStartup+1; RadioMode.Availability();
        }
        // Mods can ship their stops as a file next to their Info.json.
        static void StopFiles()
        {
            while(packs.Count>0)
            {
                var m=packs.Dequeue();
                if(m==null || !m.Active)continue;
                var file=Path.Combine(m.Path,StopFile);
                if(!File.Exists(file) || !read.Add(m.Info.Id))continue;
                try
                {
                    var p=StopPack.Parse(File.ReadAllText(file)); Api.Install(p,m.Path);
                    Log("Loaded "+StopFile+" from "+m.Info.Id+": "+p.Terminals.Length+" terminals, "+p.Sets.Length+" sets, "+p.Stops.Length+" stops.");
                }
                catch(Exception e){ Error(m.Info.Id+": "+StopFile+" was not loaded. "+e.Message); }
            }
        }

        // ---- Fuels ----
        internal static void LoadFuels()
        {
            if(DebugPanel.Enabled)StartUpdate();
            try { if(CustomCars.Start()) StartUpdate(); }
            catch(Exception e){ WarnOnce("Custom Car Loader support unavailable: "+e.Message); }
        }

        // Install a group once, on the main thread, when the consuming mod requests it.
        // Distinct Harmony owners let a failed group roll back without disabling other clients.
        static void Enable(string key,params Type[] patches)
        {
            if(active.Contains(key))return;
            if(mod==null)throw new InvalidOperationException("Require ServiceAPI in your mod's Info.json and register after it loads.");
            var h=new Harmony("net.pixelateddream.ServiceAPI."+key);
            try
            {
                foreach(var patch in patches) h.CreateClassProcessor(patch).Patch();
                active.Add(key);
            }
            catch { h.UnpatchAll(h.Id); throw; }
        }
        internal static void Tanks()
        {
            if(!active.Contains("tanks"))Enable("tanks",typeof(WriteTanks),typeof(ReadTanks),typeof(Recycle),typeof(Api.LinkCar),typeof(Api.AddMass));
        }
        internal static void Steam()
        {
            if(!active.Contains("steam"))Enable("steam",typeof(SteamBurner.Install),typeof(SteamBurner.Fire));
        }
        internal static void EnginesForCars()
        {
            if(!active.Contains("engines"))Enable("engines",typeof(Engines.Install),typeof(Engines.CoalStart),typeof(Engines.CoalHeat),typeof(Engines.Diesel));
        }
        internal static void Fluids()
        {
            Enable("fluids",typeof(SharedTerminal.ShowFluid),typeof(SharedTerminal.FillFluid));
        }
        // A fluid tank selector beside the car selector at service points with an oil terminal, once a circuit exists.
        internal static void FluidSelectors()
        {
            FluidSelector.Wanted=true;
            Sharing(); StartUpdate();
        }
        internal static void Sharing()
        {
            if(!active.Contains("sharing")) Enable("sharing",typeof(SharedTerminal.Connect),typeof(SharedTerminal.Cost),typeof(SharedTerminal.Payment),typeof(SharedTerminal.Delivery),typeof(SharedTerminal.Incompatible));
        }
        // Hose, spout or lever-only, by fuel and vehicle. Without its hooks, terminals just use the equipment they have.
        internal static void Feeds()
        {
            try { Enable("feeds",typeof(ServiceAPI.Feeds.Connection),typeof(ServiceAPI.Feeds.Ready),typeof(ServiceAPI.Feeds.Status)); }
            catch(Exception e){ WarnOnce("Fuel feeds unavailable: "+e.Message); }
        }
        static bool ticking;
        internal static void StartUpdate()=>ticking=true;
        // Turn on what a fuel type needs. Safe to repeat after a change.
        internal static void ForFuel(FuelType f)
        {
            if(f.Group!=null){ Sharing(); Feeds(); }
            if(f.Dedicated) Knobs();
            if(f.Dedicated && !Rules.Stock.ContainsKey(f.Group)) Cabinets();
            // Sounds are cosmetic. If their hooks cannot be installed, the fuel still registers and sells.
            try { if(f.Sounds!=null || f.EngineSound?.Loop!=null){ Sounds(); FuelAudio.Prefetch(f); } }
            catch(Exception e){ WarnOnce("Fuel sounds unavailable: "+e.Message); }
            try { if(f.Group=="dv.sand") Sanding(); }
            catch(Exception e){ WarnOnce("Sand effects unavailable: "+e.Message); }
            try { if(f.Combustible) EngineEffects(); }
            catch(Exception e){ WarnOnce("Engine effects unavailable: "+e.Message); }
            try { if(f.Combustible) EngineSounds(); }
            catch(Exception e){ WarnOnce("Engine sound unavailable: "+e.Message); }
        }
        // Which grade fills each native tank, saved with the car. Engine sound and effects both read it.
        internal static void Shares()
        {
            if(active.Contains("shares"))return;
            Enable("shares",typeof(ServiceAPI.EngineSounds.SaveShares),typeof(ServiceAPI.EngineSounds.LoadShares));
            ServiceAPI.EngineSounds.Active=true;
        }
        // Grip and use follow the sand in the sandbox. Enabled with the first sand grade.
        internal static void Sanding()
        {
            Shares();
            if(!active.Contains("sanding"))Enable("sanding",typeof(ServiceAPI.Sanding.Bind),typeof(ServiceAPI.Sanding.Flow));
        }
        // Power, fuel use, wear, heat, starting and emissions follow the fuel. Enabled with the first combustible fuel.
        internal static void EngineEffects()
        {
            Shares();
            if(!active.Contains("effects"))Enable("effects",typeof(FuelEffects.Bind),typeof(FuelEffects.Diesel),typeof(FuelEffects.Fire));
        }
        // Engine sound follows the fuel in the tank. Enabled with the first combustible fuel.
        internal static void EngineSounds()
        {
            Shares();
            if(active.Contains("enginesound"))return;
            Enable("enginesound",typeof(ServiceAPI.EngineSounds.Attach),typeof(ServiceAPI.EngineSounds.Detach),
                typeof(ServiceAPI.EngineSounds.VolumeHook),typeof(ServiceAPI.EngineSounds.LayerLevel));
            StartUpdate();
        }
        // Custom fill and drain sounds, only once a fuel defines them or a mod registers a clip.
        internal static void Sounds()
        {
            if(!active.Contains("sounds"))Enable("sounds",typeof(FuelAudio.Terminal));
        }
        // One cabinet per new fuel group at each yard that sells it, beside the original terminals.
        internal static void Cabinets()
        {
            GroupCabinets.Wanted=true;
            Sharing(); Stations(); Knobs();
        }
        // Selector knobs for yard-assigned grades on the original terminals.
        internal static void Knobs()
        {
            if(active.Contains("cabinets"))return;
            Enable("cabinets",typeof(GradeKnobs.OrderGuard),typeof(GradeKnobs.Screen));
            StartUpdate();
        }
        internal static void EnableDraining()
        {
            Enable("drain",typeof(Draining.Flow),typeof(Draining.Status));
        }
        internal static void Stations()
        {
            if(active.Contains("stations"))return;
            Enable("stations",typeof(Locations.Capture),typeof(Binding.Refresh),typeof(Binding.Price),
                   typeof(Binding.Status),typeof(Binding.Buy),typeof(Binding.Bought),typeof(Binding.Deliver));
            StartUpdate();
        }
        static void UpdateFuels()
        {
            try { CustomCars.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
            if(DebugPanel.Enabled)
                try { DebugPanel.Ensure(); } catch(Exception e){ WarnOnce("Debug panel: "+e.Message); }
            if(Time.realtimeSinceStartup<nextFuels)return;
            nextFuels=Time.realtimeSinceStartup+2;
            if(active.Contains("cabinets"))
                try { GradeKnobs.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
            try { Locations.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
            if(FluidSelector.Wanted || active.Contains("feeds") || !Layouts.Plain)
                try { FluidSelector.Tick(); } catch(Exception e){ WarnOnce("Terminal rows: "+e.Message); }
            if(GroupCabinets.Wanted)
                try { GroupCabinets.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
            if(active.Contains("enginesound"))
                try { ServiceAPI.EngineSounds.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
        }
    }
}
