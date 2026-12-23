using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DV.CabControls;
using DV.CabControls.Spec;
using DV.CashRegister;
using DV.ThingTypes;
using LocoSim.Resources;
using TMPro;
using UnityEngine;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    // On the placed selector: the cabinets it moved and how far. The fields are public so a cloned service point
    // keeps them (see FluidSelector.Strip).
    internal sealed class FluidSelectorCabinet : MonoBehaviour { public Transform[] Moved; public Vector3[] By; }

    // 0.3.0: a fluid tank selector, a copy of the service point's car selector placed between it and the lever
    // terminals. The car selector stays where it is. The copy takes the bay of the first terminal to its right, and
    // every terminal from there on moves one bay further right. Api.Terminals can turn it off, bring sand in beside
    // the repairs and leave space before the fuels. Its knob steps through the oil tanks of the selected vehicle: the engine oil (cylinder oil on a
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
            if(!Api.Terminals.FluidSelector || !PlayerManager.PlayerTransform || !Api.HasCircuits)return;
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
            return m.IsFlowing || (hose && (hose.IsHeldInHand || (hose.Socket && hose.Socket.GetComponentInParent<TrainCar>())));
        });
        // The whole cabinet of a terminal: its lever, screen, gauge, hose and any selector knob are children of it.
        internal static Transform Cabinet(LocoResourceModule m)
        {
            var added=m.GetComponentInParent<GroupCabinet>();
            return added?added.transform:m.transform;
        }
        // Whether a cabinet stands in the same line as a point and faces the same way. Other mods can place terminals anywhere.
        internal static bool InLine(LocoResourceModule m,Transform cabinet,Vector3 origin,Vector3 axis)
        {
            var off=Vector3.ProjectOnPlane(cabinet.position-origin,Vector3.up); off-=axis*Vector3.Dot(off,axis);
            return off.sqrMagnitude<.35f*.35f && (!m.resourceTypeText || Vector3.Dot(m.resourceTypeText.transform.right,axis)>.9f);
        }
        internal static bool OwnLayout(PitStopStation s)=>s.GetComponentsInParent<MonoBehaviour>(true).Any(c=>c && c.GetType().FullName=="ServiceTerminalApi.BuiltStop");
        // A pump or charger box that stands apart from its terminal, or null.
        internal static Transform LoosePump(LocoResourceModule m)
        {
            var hose=Feeds.Hose(m);
            if(!hose || hose.transform.IsChildOf(m.transform))return null;
            var t=hose.transform;
            while(t.parent && !m.transform.IsChildOf(t.parent))t=t.parent;
            return t.parent?t:null;
        }
        // The cabinets in line to the right of a point, nearest first, with their distance, up to the first wide space.
        // A diesel pump may stand between two of them.
        static List<(Transform Cabinet,float At,Kind Kind)> RightOf(PitStopStation s,Vector3 origin,Vector3 axis)
        {
            var all=Modules(s).Select(m=>(Cabinet:Cabinet(m),Module:m)).GroupBy(x=>x.Cabinet).Select(g=>g.First())
                .Where(x=>InLine(x.Module,x.Cabinet,origin,axis))
                .Select(x=>(x.Cabinet,At:Vector3.Dot(x.Cabinet.position-origin,axis),Kind:x.Module.GetComponentInParent<GroupCabinet>()?Kind.Added:
                    Rules.Stock.ContainsValue(x.Module.resourceType) && (!Api.Terminals.SandBesideRepairs || x.Module.resourceType!=ResourceType.Sand) && x.Module.resourceType!=ResourceType.Water?Kind.Fuel:Kind.Service))
                .Where(x=>x.At>.05f).OrderBy(x=>x.At).ToList();
            var row=new List<(Transform,float,Kind)>(); float last=0;
            foreach(var x in all)
            {
                if(x.At-last>(row.Count==0?1:1.8f))break;
                row.Add(x); last=x.At;
            }
            return row;
        }
        // Repairs and water are services, and so is sand when it goes beside them. The rest are fuels. Added cabinets come last.
        internal enum Kind { Service, Fuel, Added }
        // How far each terminal moves right to make this row: the selector's bay, the services, a gap in bays,
        // the fuels, then the added cabinets. Terminals of one kind keep their order, so the diesel pump stays last.
        internal static float[] Layout(float bay,float gap,IList<float> at,IList<Kind> row)
        {
            var by=new float[row.Count];
            var order=Enumerable.Range(0,row.Count).OrderBy(i=>row[i]).ToList();   // OrderBy is stable.
            bool services=row.Contains(Kind.Service);
            for(int slot=0;slot<order.Count;slot++)
            {
                int i=order[slot];
                by[i]=at[slot]-at[i]+bay+(services && row[i]!=Kind.Service?bay*gap:0);
            }
            return by;
        }
        // Take the selector out of a cloned service point and put the terminals back.
        internal static void Strip(GameObject clone)
        {
            foreach(var c in clone.GetComponentsInChildren<FluidSelectorCabinet>(true))
            {
                for(int i=0;c.Moved!=null && c.By!=null && i<c.Moved.Length && i<c.By.Length;i++)
                    if(c.Moved[i] && c.Moved[i].IsChildOf(clone.transform))Move(c.Moved[i],-c.By[i]);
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
            // With a free bay beside it, or no terminals there at all, nothing has to make room.
            if(right.Count>0 && right[0].At>.66f)right.Clear();
            // A stop built with Service Terminal API is laid out by its player or mod, and its pump is a piece of its own.
            if(right.Count>0 && OwnLayout(station))throw new InvalidOperationException("No free space beside the car selector. Move the terminals one place to the right.");
            float bay=right.Count==0?.342f:right[0].At;
            if(bay<.2f)throw new InvalidOperationException("The first terminal is "+bay.ToString("0.00")+" m from the car selector.");
            var by=Layout(bay,Mathf.Clamp(Api.Terminals.FuelGap,0,3),right.Select(x=>x.At).ToList(),right.Select(x=>x.Kind).ToList()).Select(d=>axis*d).ToArray();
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
                copy.transform.SetPositionAndRotation(scope.position+axis*bay,scope.rotation);
                var mark=copy.AddComponent<FluidSelectorCabinet>();
                mark.Moved=right.Select(x=>x.Cabinet).ToArray(); mark.By=by;
                var screen=copy.transform.Find(PathFrom(scope,pit.selectedCarText.transform))?.GetComponent<TextMeshPro>();
                if(!screen)throw new InvalidOperationException("Copied selector has no screen.");
                foreach(var text in new[]{pit.manualServiceText,pit.locoInRangeText})
                {
                    if(!text || !text.transform.IsChildOf(scope))continue;
                    var t=copy.transform.Find(PathFrom(scope,text.transform))?.GetComponent<TextMeshPro>();
                    if(t)t.text=text==pit.locoInRangeText?"FLUID TANK":"";
                }
                moved=true;
                for(int i=0;i<by.Length;i++)Move(right[i].Cabinet,by[i]);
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
                Main.Log("Added fluid selector at "+Locations.Yard(station.transform.position)+(right.Count==0?"":" (moved right: "+string.Join(", ",right.Select((x,i)=>x.Cabinet.name+" "+Vector3.Dot(by[i],axis).ToString("0.00")))+" m)"));
            }
            catch
            {
                copy.SetActive(false); Object.Destroy(copy);
                if(moved)for(int i=0;i<by.Length;i++)Move(right[i].Cabinet,-by[i]);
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
