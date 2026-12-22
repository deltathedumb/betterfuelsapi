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
    // 0.3.0: a fluid tank selector, a copy of the service point's car selector placed between it and the lever
    // terminals. Its knob steps through the oil tanks of the selected vehicle: the engine oil (cylinder oil on a
    // steam locomotive) and every fluid reservoir a mod registers, such as hydraulic oil. The oil terminal then
    // offers only the grades for that tank. Only the oil terminal reads it: fuel, coal, sand, water, charge and the
    // repair modules (body, wheels, powertrain) are never changed.
    internal static class FluidSelector
    {
        internal static bool Wanted;
        // Target() when a station has no working selector or no vehicle: the oil terminal is not restricted.
        internal const string None="\u0001none";
        const float Margin=.06f;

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
                try { Install(station); }
                catch(Exception e)
                {
                    Failed.Add(station,null);
                    Main.WarnOnce("Fluid selector at "+Locations.Yard(station.transform.position)+": "+e.Message);
                }
            }
        }

        // Extent along the row axis of every enabled renderer under t, relative to origin.
        static (float lo,float hi) Span(Transform t,Vector3 origin,Vector3 axis)
        {
            float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
            foreach(var r in t.GetComponentsInChildren<Renderer>(true))
            {
                if(!r.enabled)continue;
                var b=r.bounds;
                for(int i=0;i<8;i++)
                {
                    var p=b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                    var d=Vector3.Dot(p-origin,axis); lo=Mathf.Min(lo,d); hi=Mathf.Max(hi,d);
                }
            }
            return (lo,hi);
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
            var origin=scope.position;
            var self=Span(scope,origin,axis);
            float width=self.hi-self.lo;
            if(float.IsInfinity(width) || width<=0 || width>1.6f)throw new InvalidOperationException("The car selector cabinet is "+width.ToString("0.00")+" m wide.");

            // The nearest lever terminal along the row decides which side the copy goes.
            var modules=station.locoResourceModules?station.locoResourceModules.resourceModules.Where(m=>m).ToList():new List<LocoResourceModule>();
            if(modules.Count==0)throw new InvalidOperationException("No lever terminals.");
            var near=modules.OrderBy(m=>Mathf.Abs(Vector3.Dot(m.transform.position-origin,axis))).First();
            float dir=Mathf.Sign(Vector3.Dot(near.transform.position-origin,axis));
            var nearSpan=Span(near.resourceTypeText?near.resourceTypeText.transform.parent:near.transform,origin,axis);
            // Free space between the selector's edge and the terminal's edge on that side.
            float edge=dir>0?self.hi:-self.lo, other=dir>0?nearSpan.lo:-nearSpan.hi;
            float free=other-edge, need=width+2*Margin;
            float shift=0;
            if(free<need)
            {
                // Make room by moving the car selector away from the terminals, if it is not baked into the scene.
                if(scope.GetComponentsInChildren<Renderer>(true).Any(r=>r.isPartOfStaticBatch) || scope.gameObject.isStatic)
                    throw new InvalidOperationException("No room beside the car selector, and it cannot be moved.");
                shift=need-free;
                Move(scope,-axis*dir*shift);
                edge-=shift; free=need;
            }
            float centre=edge+free/2;   // Along +dir from the original origin.

            var copy=Locations.InactiveClone(scope,scope.parent);
            try
            {
                copy.name="BetterFuelsApi.FluidSelector";
                // Only the knob and the cabinet: no second car-selection logic, triggers or registers.
                foreach(var c in copy.GetComponentsInChildren<Component>(true))
                    if(c is PitStop || c is PitStopStation || c is CashRegisterBase || (c is Collider col && col.isTrigger))Object.DestroyImmediate(c);
                Locations.CleanControls(copy);
                Knobs.OwnHoverZones(copy,scope);
                copy.transform.SetPositionAndRotation(scope.position,scope.rotation);
                // Put the copy's centre at the centre of the gap.
                var span=Span(copy.transform,origin,axis);
                copy.transform.position+=axis*(dir*centre-(span.lo+span.hi)/2);
                var screen=copy.transform.Find(PathFrom(scope,pit.selectedCarText.transform))?.GetComponent<TextMeshPro>();
                if(!screen)throw new InvalidOperationException("Copied selector has no screen.");
                foreach(var text in new[]{pit.manualServiceText,pit.locoInRangeText})
                {
                    if(!text || !text.transform.IsChildOf(scope))continue;
                    var t=copy.transform.Find(PathFrom(scope,text.transform))?.GetComponent<TextMeshPro>();
                    if(t)t.text=text==pit.locoInRangeText?"FLUID TANK":"";
                }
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
                Main.Log("Added fluid selector at "+Locations.Yard(station.transform.position)+(shift>0?" (car selector moved "+shift.ToString("0.00")+" m)":""));
            }
            catch
            {
                copy.SetActive(false); Object.Destroy(copy);
                if(shift>0)Move(scope,axis*dir*shift);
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
            p.Screen.text=!p.Car?"NO VEHICLE":p.Tanks.Count==0?"NO OIL TANKS":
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
