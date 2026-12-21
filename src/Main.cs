using System;
using System.Collections.Generic;
using UnityModManagerNet;
using UnityEngine;
using HarmonyLib;

[assembly:System.Reflection.AssemblyVersion("0.2.1.0")]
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

        // Loading this dependency alone must leave the game and file system untouched.
        public static bool Load(UnityModManager.ModEntry entry)
        {
            mod=entry??throw new ArgumentNullException(nameof(entry));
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
        internal static void Sharing()
        {
            if(!active.Contains("sharing")) Enable("sharing",typeof(SharedTerminal.Connect),typeof(SharedTerminal.Cost),typeof(SharedTerminal.Payment),typeof(SharedTerminal.Delivery));
        }
        internal static void Stations()
        {
            if(active.Contains("stations"))return;
            Enable("stations",typeof(Locations.Capture),typeof(Binding.Refresh),typeof(Binding.Price),
                   typeof(Binding.Status),typeof(Binding.Buy),typeof(Binding.Deliver));
            mod.OnUpdate+=Update;
        }
        static void Update(UnityModManager.ModEntry entry,float dt)
        {
            if(Time.realtimeSinceStartup<next)return;
            next=Time.realtimeSinceStartup+2;
            try { Locations.Tick(); } catch(Exception e){ WarnOnce(e.ToString()); }
        }
    }
}
