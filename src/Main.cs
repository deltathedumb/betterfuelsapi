using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using UnityModManagerNet;
using UnityEngine;
using HarmonyLib;

[assembly:System.Reflection.AssemblyVersion("0.3.0.0")]
namespace BetterFuelsApi
{
    public static class Main
    {
        static UnityModManager.ModEntry mod;
        static readonly HashSet<string> warnings=new HashSet<string>();
        static readonly HashSet<string> active=new HashSet<string>();
        static float next;
        internal static void WarnOnce(string message) { if(warnings.Add(message)) mod?.Logger?.Warning(message); }
        internal static void Log(string message) => mod?.Logger?.Log(message);
        internal static void Error(string message) => mod?.Logger?.Error(message);

        // Loading this dependency alone must leave the game and file system untouched. The only exception
        // is reading BetterFuels.json from Custom Car Loader car mods, when CCL is installed.
        public static bool Load(UnityModManager.ModEntry entry)
        {
            mod=entry??throw new ArgumentNullException(nameof(entry));
            entry.OnGUI=DebugPanel.OnGUI;
            DebugPanel.Start(entry);
            if(DebugPanel.Enabled)StartUpdate();
            try { if(CustomCars.Start()) StartUpdate(); }
            catch(Exception e){ WarnOnce("Custom Car Loader support unavailable: "+e.Message); }
            return true;
        }

        // Install a group once, on the main thread, when the consuming mod requests it.
        // Distinct Harmony owners let a failed group roll back without disabling other clients.
        static void Enable(string key,params Type[] patches)
        {
            if(active.Contains(key))return;
            if(mod==null)throw new InvalidOperationException("Require BetterFuelsApi in your mod's Info.json and register after it loads.");
            var h=new Harmony("net.pixelateddream.BetterFuelsApi."+key);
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
            try { Enable("feeds",typeof(BetterFuelsApi.Feeds.Connection),typeof(BetterFuelsApi.Feeds.Ready),typeof(BetterFuelsApi.Feeds.Status)); }
            catch(Exception e){ WarnOnce("Fuel feeds unavailable: "+e.Message); }
        }
        static bool ticking;
        static void StartUpdate()
        {
            if(ticking)return;
            mod.OnUpdate+=Update;
            ticking=true;
        }
        // Turn on what a fuel type needs. Safe to repeat after a change.
        internal static void ForFuel(FuelType f)
        {
            if(f.Group!=null){ Sharing(); Feeds(); }
            if(f.Dedicated) Knobs();
            if(f.Dedicated && !Rules.Stock.ContainsKey(f.Group)) Cabinets();
            // Sounds are cosmetic. If their hooks cannot be installed, the fuel still registers and sells.
            try { if(f.Sounds!=null || f.EngineSound?.Loop!=null){ Sounds(); FuelAudio.Prefetch(f); } }
            catch(Exception e){ WarnOnce("Fuel sounds unavailable: "+e.Message); }
            try { if(f.Combustible) EngineEffects(); }
            catch(Exception e){ WarnOnce("Engine effects unavailable: "+e.Message); }
            try { if(f.Combustible) EngineSounds(); }
            catch(Exception e){ WarnOnce("Engine sound unavailable: "+e.Message); }
        }
        // Which grade fills each native tank, saved with the car. Engine sound and effects both read it.
        internal static void Shares()
        {
            if(active.Contains("shares"))return;
            Enable("shares",typeof(BetterFuelsApi.EngineSounds.SaveShares),typeof(BetterFuelsApi.EngineSounds.LoadShares));
            BetterFuelsApi.EngineSounds.Active=true;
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
            Enable("enginesound",typeof(BetterFuelsApi.EngineSounds.Attach),typeof(BetterFuelsApi.EngineSounds.Detach),
                typeof(BetterFuelsApi.EngineSounds.VolumeHook),typeof(BetterFuelsApi.EngineSounds.LayerLevel));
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
            Enable("cabinets",typeof(BetterFuelsApi.Knobs.OrderGuard),typeof(BetterFuelsApi.Knobs.Screen));
            StartUpdate();
        }
        internal static void EnableDraining()
        {
            Enable("drain",typeof(Draining.Lever),typeof(Draining.Flow),typeof(Draining.Disconnect),typeof(Draining.Freeze),typeof(Draining.DisplayAfterRefresh),typeof(Draining.Price),typeof(Draining.Reset),typeof(Draining.Checkout),typeof(Draining.Commit));
        }
        // The FUEL DRAIN radio mode. One Awake hook and no polling of our own.
        internal static void Radio()
        {
            if(active.Contains("radio"))return;
            Enable("radio",typeof(CommsDrain.Inject));
            CommsDrain.AttachLoaded();
        }
        internal static void Stations()
        {
            if(active.Contains("stations"))return;
            Enable("stations",typeof(Locations.Capture),typeof(Binding.Refresh),typeof(Binding.Price),
                   typeof(Binding.Status),typeof(Binding.Buy),typeof(Binding.Bought),typeof(Binding.Deliver));
            StartUpdate();
        }
        static void Update(UnityModManager.ModEntry entry,float dt)
        {
            try { CustomCars.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
            if(DebugPanel.Enabled)
                try { DebugPanel.Ensure(); } catch(Exception e){ WarnOnce("Debug panel: "+e.Message); }
            if(Time.realtimeSinceStartup<next)return;
            next=Time.realtimeSinceStartup+2;
            if(active.Contains("cabinets"))
                try { BetterFuelsApi.Knobs.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
            try { Locations.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
            if(FluidSelector.Wanted)
                try { FluidSelector.Tick(); } catch(Exception e){ WarnOnce("Fluid selector: "+e.Message); }
            if(GroupCabinets.Wanted)
                try { GroupCabinets.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
            if(active.Contains("enginesound"))
                try { BetterFuelsApi.EngineSounds.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
        }
    }
}
