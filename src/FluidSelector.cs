using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DV.CabControls;
using DV.CabControls.Spec;
using DV.CashRegister;
using LocoSim.Resources;
using TMPro;
using UnityEngine;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    // On the placed selector. Shift is public so a cloned service point keeps it (see FluidSelector.Strip).
    internal sealed class FluidSelectorCabinet : MonoBehaviour { public Vector3 Shift; }

    // 0.3.0: a fluid tank selector, a copy of the service point's car selector placed between it and the lever
    // terminals. The car selector stays where it is. The copy takes the bay of the first terminal to its right, and
    // every terminal from there on moves one bay further right. Its knob steps through the oil tanks of the selected vehicle: the engine oil (cylinder oil on a
    // steam locomotive) and every fluid reservoir a mod registers, such as hydraulic oil. The oil terminal then
    // offers only the grades for that tank. Only the oil terminal reads it: fuel, coal, sand, water, charge and the
    // repair modules (body, wheels, powertrain) are never changed.
    internal static class FluidSelector
    {
        internal static bool Wanted;
        // Target() when a station has no working selector or no vehicle: the oil terminal is not restricted.
        internal const string None="\u0001none";

        sealed class Panel
        {
            internal PitStopStation Station;
            internal GameObject Root;
            internal TextMeshPro Screen;
            internal SteppedJoint Joint;
            internal AudioClip Error;
            internal readonly List<(string Circuit,string Label)> Tanks=new List<(string,string)>();
            internal int Index;
            internal TrainCar Car;
        }
        static readonly ConditionalWeakTable<PitStopStation,Panel> Panels=new ConditionalWeakTable<PitStopStation,Panel>();
        static readonly ConditionalWeakTable<PitStopStation,object> Failed=new ConditionalWeakTable<PitStopStation,object>();

        // The circuit of the chosen tank (null for the engine oil), or None.
        internal static string Target(PitStopStation s)
        {
            if(!s || !Panels.TryGetValue(s,out var p) || !p.Root || p.Car==null || !p.Car || p.Tanks.Count==0)return None;
            return p.Tanks[Math.Min(p.Index,p.Tanks.Count-1)].Circuit;
        }

        static IEnumerable<SharedTerminal> OilTerminals(PitStopStation s)=>
            Api.SharedTerminals.Where(t=>t.Native && t.Group=="dv.oil" && t.Station==s);

        internal static void Tick()
        {
            if(!PlayerManager.PlayerTransform || !Api.HasCircuits)return;
            foreach(var station in Object.FindObjectsOfType<PitStopStation>())
            {
                if(!station || !station.isActiveAndEnabled || !station.pitstop || station.GetComponentInParent<CreatedStop>())continue;
                if(Panels.TryGetValue(station,out var panel))
                {
                    if(!panel.Root){ Panels.Remove(station); continue; }
                    if(!panel.Joint)Bind(panel);
                    continue;
                }
                if(Failed.TryGetValue(station,out _) || !OilTerminals(station).Any())continue;
                if(InUse(station))continue;   // Try again on a later tick.
                try { Install(station); }
                catch(Exception e)
                {
                    Failed.Add(station,null);
                    Main.WarnOnce("Fluid selector at "+Locations.Yard(station.transform.position)+": "+e.Message);
                }
            }
        }

        static IEnumerable<LocoResourceModule> Modules(PitStopStation s)=>
            s.locoResourceModules && s.locoResourceModules.resourceModules!=null?s.locoResourceModules.resourceModules.Where(m=>m):Enumerable.Empty<LocoResourceModule>();
        // A terminal can't move while it is filling or its hose is in someone's hand or on a vehicle.
        static bool InUse(PitStopStation s)=>Modules(s).Any(m=>
        {
            var hose=Feeds.Hose(m);
            return m.IsFlowing || (hose && (hose.IsHeldInHand || (hose.Socket && !hose.Socket.transform.IsChildOf(Cabinet(m)))));
        });
        // The whole cabinet of a terminal: its lever, screen, gauge, hose and any selector knob are children of it.
        internal static Transform Cabinet(LocoResourceModule m)
        {
            var added=m.GetComponentInParent<GroupCabinet>();
            return added?added.transform:m.transform;
        }
        // The cabinets on the along side of a point, nearest first, with their distance.
        static List<(Transform Cabinet,float At)> RightOf(PitStopStation s,Vector3 origin,Vector3 axis)=>
            Modules(s).Select(Cabinet).Distinct().Select(c=>(c,Vector3.Dot(c.position-origin,axis))).Where(x=>x.Item2>.05f).OrderBy(x=>x.Item2).ToList();

        // Take the selector out of a cloned service point and close the bay it opened.
        internal static void Strip(GameObject clone)
        {
            foreach(var c in clone.GetComponentsInChildren<FluidSelectorCabinet>(true))
            {
                var station=clone.GetComponentInChildren<PitStopStation>(true);
                if(station)foreach(var x in RightOf(station,c.transform.position,c.Shift.normalized))Move(x.Cabinet,-c.Shift);
                Object.DestroyImmediate(c.gameObject);
            }
        }
        static string PathFrom(Transform root,Transform t)
        {
            var parts=new List<string>();
            for(var x=t;x && x!=root;x=x.parent)parts.Insert(0,x.name);
            return string.Join("/",parts);
        }

        static void Install(PitStopStation station)
        {
            var pit=station.pitstop;
            if(!pit.selectorKnob || !pit.selectedCarText)throw new InvalidOperationException("The service point has no car selector to copy.");
            // The selector cabinet: the lowest object holding both the knob and its screen.
            var scope=pit.selectorKnob.transform;
            while(scope && !pit.selectedCarText.transform.IsChildOf(scope))scope=scope.parent;
            if(!scope)throw new InvalidOperationException("Car selector parts have no common parent.");
            var register=CashRegisterBase.allCashRegisters.OfType<CashRegisterWithModules>().FirstOrDefault(r=>r && r.transform.IsChildOf(scope));
            if(scope.GetComponentsInChildren<LocoResourceModule>(true).Length>0 || station.transform.IsChildOf(scope) || register)
                throw new InvalidOperationException("The car selector shares its object with other terminals.");
            var face=pit.selectedCarText.transform;
            var axis=Vector3.ProjectOnPlane(face.right,Vector3.up).normalized;
            if(axis.sqrMagnitude<.5f)throw new InvalidOperationException("The car selector is not upright.");
            // Everything in the row right of the car selector. The register and charger are on its left.
            var right=RightOf(station,scope.position,axis);
            if(right.Count==0)throw new InvalidOperationException("No lever terminals right of the car selector.");
            float bay=right[0].At;
            if(bay<.2f || bay>1)throw new InvalidOperationException("The first terminal is "+bay.ToString("0.00")+" m from the car selector.");
            var shift=axis*bay;
            bool moved=false;

            var copy=Locations.InactiveClone(scope,scope.parent);
            try
            {
                copy.name="BetterFuelsApi.FluidSelector";
                // Only the knob and the cabinet: no second car-selection logic, triggers or registers.
                foreach(var c in copy.GetComponentsInChildren<Component>(true))
                    if(c is PitStop || c is PitStopStation || c is CashRegisterBase || (c is Collider col && col.isTrigger))Object.DestroyImmediate(c);
                Locations.CleanControls(copy);
                Knobs.OwnHoverZones(copy,scope);
                copy.transform.SetPositionAndRotation(scope.position+shift,scope.rotation);
                copy.AddComponent<FluidSelectorCabinet>().Shift=shift;
                var screen=copy.transform.Find(PathFrom(scope,pit.selectedCarText.transform))?.GetComponent<TextMeshPro>();
                if(!screen)throw new InvalidOperationException("Copied selector has no screen.");
                foreach(var text in new[]{pit.manualServiceText,pit.locoInRangeText})
                {
                    if(!text || !text.transform.IsChildOf(scope))continue;
                    var t=copy.transform.Find(PathFrom(scope,text.transform))?.GetComponent<TextMeshPro>();
                    if(t)t.text=text==pit.locoInRangeText?"FLUID TANK":"";
                }
                moved=true;
                foreach(var x in right)Move(x.Cabinet,shift);
                copy.SetActive(true);
                foreach(var spec in copy.GetComponentsInChildren<ControlSpec>(true))
                {
                    if(!spec.gameObject.activeInHierarchy || spec.GetComponent<ControlImplBase>())continue;
                    ControlsInstantiatorBase.Instance.Spawn(spec);
                }
                var panel=new Panel{Station=station,Root=copy,Screen=screen,Error=pit.errorSound};
                Panels.Add(station,panel);
                pit.CarSelected+=()=>Refresh(panel);
                pit.CarEntered+=()=>Refresh(panel);
                pit.CarExited+=()=>Refresh(panel);
                Bind(panel);
                Refresh(panel);
                Main.Log("Added fluid selector at "+Locations.Yard(station.transform.position)+" ("+right.Count+" terminals moved "+bay.ToString("0.00")+" m right)");
            }
            catch
            {
                copy.SetActive(false); Object.Destroy(copy);
                if(moved)foreach(var x in right)Move(x.Cabinet,-shift);
                throw;
            }
        }
        // Move a cabinet and any hover zones of its controls that live outside it.
        static void Move(Transform scope,Vector3 by)
        {
            var outside=new HashSet<Transform>();
            foreach(var spec in scope.GetComponentsInChildren<ControlSpec>(true))
            {
                var field=HarmonyLib.AccessTools.Field(spec.GetType(),"nonVrStaticInteractionArea");
                if(field?.GetValue(spec) is Component area && area && !area.transform.IsChildOf(scope))outside.Add(area.transform);
            }
            scope.position+=by;
            foreach(var t in outside)t.position+=by;
        }

        static void Bind(Panel p)
        {
            var joint=p.Root.GetComponentInChildren<SteppedJoint>(true);
            if(!joint)return;
            p.Joint=joint;
            joint.PositionChanged+=args=>Step(p,args.delta);
        }

        static void Step(Panel p,float delta)
        {
            if(delta==0 || !p.Root)return;
            string refuse=p.Tanks.Count<2?(p.Car?"ONE TANK ONLY":"NO VEHICLE")
                :OilTerminals(p.Station).Any(t=>t.HasBasket)?"PAY OR CANCEL FIRST":null;
            if(refuse!=null)
            {
                if(p.Error)AudioSource.PlayClipAtPoint(p.Error,p.Root.transform.position);
                if(p.Screen)p.Screen.text=refuse;
                return;
            }
            p.Index=((p.Index+(delta>0?1:-1))%p.Tanks.Count+p.Tanks.Count)%p.Tanks.Count;
            Show(p);
            Apply(p);
        }

        static void Refresh(Panel p)
        {
            try
            {
                var pit=p.Station?p.Station.pitstop:null;
                var car=pit && pit.IsOccupied?pit.SelectedCar:null;
                var before=p.Index<p.Tanks.Count?p.Tanks[p.Index].Circuit:null;
                p.Tanks.Clear();
                if(car)
                {
                    var containers=car.SimController?car.SimController.resourceContainerController?.resourceContainers:null;
                    if(containers!=null && containers.Any(c=>c!=null && c.resourceType==ResourceContainerType.OIL && c.capacity>0))
                        p.Tanks.Add((null,Api.IsSteam(car)?"CYLINDER OIL":"ENGINE OIL"));
                    foreach(var r in Api.ReservoirsOf(car))
                        p.Tanks.Add((r.Circuit,Api.CircuitNames.TryGetValue(r.Circuit,out var n)?n:r.Circuit.ToUpperInvariant()));
                }
                if(!ReferenceEquals(car,p.Car))
                {
                    p.Car=car;
                    p.Index=0;
                }
                else p.Index=Math.Max(0,p.Tanks.FindIndex(x=>x.Circuit==before));
                Show(p);
                Apply(p);
            }
            catch(Exception e){ Main.WarnOnce("Fluid selector: "+e.Message); }
        }

        static void Show(Panel p)
        {
            if(!p.Screen)return;
            p.Screen.text=!p.Car?"NO VEHICLE":p.Tanks.Count==0?SharedTerminal.NoTank.ToUpperInvariant():
                p.Tanks[p.Index].Label+(p.Tanks.Count>1?"  "+(p.Index+1)+"/"+p.Tanks.Count:"");
        }

        // Move each oil terminal onto something the chosen tank takes, and refresh its label.
        static void Apply(Panel p)
        {
            foreach(var t in OilTerminals(p.Station))
            {
                if(t.HasBasket)continue;
                if(t.Allowed(t.SelectedId))
                {
                    t.TrySelect(t.SelectedId,out _);
                    continue;
                }
                foreach(var id in t.Choices)
                    if(t.TrySelect(id,out _))break;
            }
        }
    }
}
