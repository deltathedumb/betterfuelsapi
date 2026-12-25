using System;
using System.Collections.Generic;
using System.Linq;
using DV.CabControls;
using DV.CabControls.Spec;
using DV.CashRegister;
using DV.Interaction;
using DV.ThingTypes;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // Untouched copies of the game's own service stops, taken as they load and kept switched off. Everything this mod
    // builds is a copy of these, so it looks and works like the originals.
    internal static class Templates
    {
        internal sealed class Template
        {
            internal GameObject Copy;
            internal PitStopStation Station=>Copy.GetComponentInChildren<PitStopStation>(true);
            internal CashRegisterWithModules Register=>Copy.GetComponentInChildren<CashRegisterWithModules>(true);
            internal LocoResourceModule Module(ResourceType type)=>Copy.GetComponentsInChildren<LocoResourceModule>(true).FirstOrDefault(m=>m.resourceType==type);
            float? rail;
            // How far the game puts the pit trigger above the rails here.
            internal float AboveRail
            {
                get
                {
                    if(rail==null)
                    {
                        var at=Station.pitstop.transform.position;
                        var spot=Tracks.Nearest(at,4,Tracks.All);
                        if(!spot.Valid)return 0;
                        rail=Mathf.Clamp(at.y-spot.Position.y,-1,2);
                    }
                    return rail.Value;
                }
            }
        }
        internal static Template Main,Coal,Water;
        // Each look of tower the game has, by name.
        static readonly Dictionary<string,Template> towers=new Dictionary<string,Template>();
        static GameObject solid;
        internal const string PlateName="ServiceStationMarker";
        // The striped plate on the track. The one with the grate if any stop has it, or else the closed one.
        internal static Transform Plate(string kind)=>kind==StopDef.Solid && solid?solid.transform:PlateIn(Coal,"-open")??PlateIn(Main,"-open")??PlateIn(Main,"");
        static Transform PlateIn(Template t,string kind)
        {
            if(t==null || !t.Copy)return null;
            foreach(Transform c in t.Copy.transform)if(c.name.StartsWith(PlateName+kind))return c;
            return null;
        }
        internal static bool Ready=>Main!=null && Main.Copy;
        internal static bool Has(TerminalDef t)=>For(t)?.Module(t.Type) && Components.Has(t.Outlet);
        internal static Template For(TerminalDef t,string model=null)
        {
            if(model!=null && towers.TryGetValue(model,out var look) && look.Copy && look.Module(t.Type))return look;
            var x=t.Type==ResourceType.Coal?Coal:t.Type==ResourceType.Water?Water:Main;
            return x!=null && x.Copy?x:null;
        }

        [HarmonyPatch(typeof(PitStopStation),"OnEnable")]
        internal static class Capture
        {
            static void Prefix(PitStopStation __instance)
            {
                try { Consider(__instance); } catch(Exception e){ ServiceAPI.Main.WarnOnce("Could not copy a service stop: "+e.Message); }
            }
        }
        static void Consider(PitStopStation station)
        {
            if(station.GetComponentInParent<BuiltStop>() || !station.transform.parent || !station.pitstop || !station.locoResourceModules)return;
            var root=station.transform.parent;
            var modules=station.locoResourceModules.resourceModules;
            if(modules==null)return;
            if(!solid)
                foreach(Transform c in root)
                    if(c.name.StartsWith(PlateName+"-closed")){ solid=Clone(c.gameObject,root.parent); solid.name="ServiceAPI template plate"; break; }
            if(root.name.StartsWith("GeneralServiceStation"))
            {
                // Keep the fullest one: only some yards have the charger.
                if(Ready && Main.Copy.GetComponentsInChildren<LocoResourceModule>(true).Length>=modules.Length)return;
                if(Main!=null && Main.Copy)Object.Destroy(Main.Copy);
                Main=Take(root);
            }
            else if(modules.Any(m=>m && (m.resourceType==ResourceType.Coal || m.resourceType==ResourceType.Water)))
            {
                var kind=Existing.Kind(root.name);
                if(towers.TryGetValue(kind,out var known) && known.Copy)return;
                var t=towers[kind]=Take(root);
                if(t.Module(ResourceType.Coal)){ if(Coal==null || !Coal.Copy)Coal=t; }
                else if(Water==null || !Water.Copy)Water=t;
            }
        }
        static Template Take(Transform root)
        {
            var copy=Clone(root.gameObject,root.parent);
            copy.name="ServiceAPI template "+root.name;
            // Pieces other mods may have added already.
            foreach(var t in copy.GetComponentsInChildren<Transform>(true).Where(t=>t.name.StartsWith("ServiceAPI.")).ToList())
                if(t)Object.DestroyImmediate(t.gameObject);
            Knobs.Strip(copy);
            // A mod may have hidden a hose from the game for the moment.
            foreach(var m in copy.GetComponentsInChildren<LocoResourceModule>(true))if(!m.resourceHose)m.resourceHose=m.GetComponentInChildren<PluggableObject>(true);
            Clean(copy);
            copy.AddComponent<BuiltStop>();
            return new Template{Copy=copy};
        }

        // A copy that is off from the start, so nothing in it wakes up before it is ready.
        internal static GameObject Clone(GameObject source,Transform parent)
        {
            var stage=new GameObject("ServiceAPI staging");
            stage.SetActive(false);
            stage.transform.SetParent(parent,false);
            try
            {
                var copy=Object.Instantiate(source,stage.transform,false);
                foreach(var c in copy.GetComponentsInChildren<MonoBehaviour>(true))
                    if(c && c.GetType().Name=="DVConvertToEntity")Object.DestroyImmediate(c);
                copy.SetActive(false);
                copy.transform.SetParent(parent,false);
                return copy;
            }
            finally{ Object.Destroy(stage); }
        }
        // Controls build their joints and handlers when they wake. A copy of one that already did would carry them twice.
        internal static void Clean(GameObject copy)
        {
            foreach(var spec in copy.GetComponentsInChildren<ControlSpec>(true))
            {
                var control=spec.GetComponent<ControlImplBase>();
                if(!control)continue;
                bool turns=control is RotaryBase || control is LeverBase;
                foreach(var c in spec.GetComponents<Component>())
                {
                    if(!c)continue;
                    var name=c.GetType().Name;
                    if(c==control || name.StartsWith("GrabHandler") || name=="RotaryAmplitudeChecker" ||
                        (turns && (name=="SteppedJoint" || name=="HingeJointAngleFix" || name=="RotaryAudio" || name=="LeverAudio" || c is HingeJoint)) ||
                        (control is ButtonBase && c is ConfigurableJoint))Object.DestroyImmediate(c);
                }
                if(turns || (spec is Button b && b.createRigidbody))
                {
                    var body=spec.GetComponent<Rigidbody>();
                    if(body)Object.DestroyImmediate(body);
                }
            }
            foreach(var area in copy.GetComponentsInChildren<StaticInteractionArea>(true))
            {
                AccessTools.Field(typeof(StaticInteractionArea),"grabHandler")?.SetValue(area,null);
                foreach(var c in area.GetComponentsInChildren<Component>(true))
                    if(c && c.GetType().Name=="GOActiveDetector")Object.DestroyImmediate(c);
            }
        }
    }
}
