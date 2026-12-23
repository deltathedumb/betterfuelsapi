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
    // On a yard's row of terminals: the cabinets that were moved and how far. The fields are public so a cloned service
    // point keeps them (see FluidSelector.Strip).
    internal sealed class MovedRow : MonoBehaviour
    {
        public Transform[] Moved; public Vector3[] By;
        // Outlets that went across the track, and where they were beside their terminals.
        public Transform[] Outlets; public Vector3[] At; public Quaternion[] Turn;
    }

    // 0.3.0: the row of terminals at each of the game's service points, made of Service Terminal API's components.
    // - The fluid tank selector stands between the car selector and the terminals, once a mod registers a fluid circuit.
    //   Its knob steps through the oil tanks of the selected vehicle: the engine oil (cylinder oil on a steam locomotive)
    //   and every fluid reservoir a mod registers, such as hydraulic oil. The oil terminal then offers only the grades for
    //   that tank. No other terminal reads it.
    // - Every fuel type has its own terminal and its own outlet. A native group whose Feed is Hose, but which the game gives
    //   no hose, gets a diesel outlet of its own beside its terminal.
    // The terminals to the right make room. Api.Terminals can turn the selector off, bring sand in beside the repairs and
    // leave space before the fuels. A stop built with Service Terminal API has these as parts of its own, placed by its
    // player or mod, so there only the tank selector's screen and knob are served.
    internal static class FluidSelector
    {
        internal static bool Wanted;
        // Target() when a station has no working selector or no vehicle: the oil terminal is not restricted.
        internal const string None="\u0001none";

        sealed class Panel
        {
            internal PitStopStation Station;
            internal ServiceTerminalApi.TankSelector Tank;
            internal readonly List<(string Circuit,string Label)> Tanks=new List<(string,string)>();
            internal int Index;
            internal TrainCar Car;
        }
        static readonly ConditionalWeakTable<PitStopStation,Panel> Panels=new ConditionalWeakTable<PitStopStation,Panel>();
        static readonly ConditionalWeakTable<PitStopStation,object> Failed=new ConditionalWeakTable<PitStopStation,object>();

        // The circuit of the chosen tank (null for the engine oil), or None.
        internal static string Target(PitStopStation s)
        {
            if(!s || !Panels.TryGetValue(s,out var p) || !p.Tank.Root || p.Car==null || !p.Car || p.Tanks.Count==0)return None;
            return p.Tanks[Math.Min(p.Index,p.Tanks.Count-1)].Circuit;
        }

        static IEnumerable<SharedTerminal> OilTerminals(PitStopStation s)=>
            Api.SharedTerminals.Where(t=>t.Native && t.Group=="dv.oil" && t.Station==s);

        internal static void Tick()
        {
            bool selectors=ServiceTerminalApi.Api.UseTankSelectors=Wanted && Api.Terminals.FluidSelector && Api.HasCircuits;
            if(!PlayerManager.PlayerTransform || !ServiceTerminalApi.Api.Ready)return;
            foreach(var station in Object.FindObjectsOfType<PitStopStation>())
            {
                if(!station || !station.isActiveAndEnabled || !station.pitstop || station.GetComponentInParent<CreatedStop>())continue;
                bool has=Panels.TryGetValue(station,out _);
                var stop=ServiceTerminalApi.Api.GetStopOf(station);
                if(stop!=null)
                {
                    if(!has && stop.TankSelector!=null)Attach(station,stop.TankSelector);
                    continue;
                }
                // Yards are laid out when the player comes near, with everything around them loaded.
                if(Failed.TryGetValue(station,out _) || (station.transform.position-PlayerManager.PlayerTransform.position).sqrMagnitude>Near*Near)continue;
                bool selector=selectors && !has && OilTerminals(station).Any();
                var bare=Modules(station).Where(NeedsOutlet).ToList();
                bool pumps=Api.Terminals.PumpsAcross && !Crossed.TryGetValue(station,out _) && Modules(station).Any(HasPump);
                if((!selector && bare.Count==0 && !pumps) || InUse(station))continue;   // In use: try again on a later tick.
                try { Install(station,selector,bare); }
                catch(Exception e)
                {
                    Failed.Add(station,null);
                    Main.WarnOnce("Terminals at "+Locations.Yard(station.transform.position)+": "+e.Message);
                }
            }
        }
        // One of the game's terminals whose fuel is to go through a hose, and that has none. It gets its own.
        static bool NeedsOutlet(LocoResourceModule m)
        {
            if(m.GetComponentInParent<GroupCabinet>() || Feeds.Hose(m) || Feeds.HasSpout(m))return false;
            var group=Rules.Stock.FirstOrDefault(x=>x.Value==m.resourceType).Key;
            return group!=null && Api.GetFuelFeed(group,null)==FuelFeed.Hose;
        }
        const string Outlet="DieselOutlet";
        const float Near=150;
        // Stations whose pumps have been across the track, or have no room there.
        static readonly ConditionalWeakTable<PitStopStation,object> Crossed=new ConditionalWeakTable<PitStopStation,object>();
        // A cabinet with an outlet was added: place the pumps again.
        internal static void PumpAdded(PitStopStation station)=>Crossed.Remove(station);
        static bool HasPump(LocoResourceModule m)=>Feeds.Hose(m) is PluggableObject hose && hose && hose.connectionTag=="diesel-hose" && hose.transform.IsChildOf(m.transform);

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
        // extra is the room each needs to its right for an outlet it is about to get.
        internal static float[] Layout(float bay,float gap,IList<float> at,IList<Kind> row,IList<float> extra=null)
        {
            var by=new float[row.Count];
            var order=Enumerable.Range(0,row.Count).OrderBy(i=>row[i]).ToList();   // OrderBy is stable.
            bool services=row.Contains(Kind.Service);
            float push=0;
            for(int slot=0;slot<order.Count;slot++)
            {
                int i=order[slot];
                by[i]=at[slot]-at[i]+bay+(services && row[i]!=Kind.Service?bay*gap:0)+push;
                if(extra!=null)push+=extra[i];
            }
            return by;
        }
        // Put the terminals of a cloned service point back where the game has them, without what was added.
        internal static void Strip(GameObject clone)
        {
            // The last move first.
            foreach(var c in clone.GetComponentsInChildren<MovedRow>(true).Reverse())
            {
                for(int i=0;c.Outlets!=null && i<c.Outlets.Length;i++)
                    if(c.Outlets[i] && c.Outlets[i].IsChildOf(clone.transform)){ c.Outlets[i].localPosition=c.At[i]; c.Outlets[i].localRotation=c.Turn[i]; }
                for(int i=0;c.Moved!=null && c.By!=null && i<c.Moved.Length && i<c.By.Length;i++)
                    if(c.Moved[i] && c.Moved[i].IsChildOf(clone.transform))Move(c.Moved[i],-c.By[i]);
                Object.DestroyImmediate(c.gameObject);
            }
            foreach(var t in clone.GetComponentsInChildren<Transform>(true).Where(t=>t.name=="ServiceTerminalApi."+Outlet).ToList())
                if(t)Object.DestroyImmediate(t.gameObject);
        }

        static void Install(PitStopStation station,bool selector,List<LocoResourceModule> bare)
        {
            var pit=station.pitstop;
            if(!pit.selectorKnob || !pit.selectedCarText)throw new InvalidOperationException("The service point has no car selector.");
            // The selector cabinet: the lowest object holding both the knob and its screen.
            var scope=pit.selectorKnob.transform;
            while(scope && !pit.selectedCarText.transform.IsChildOf(scope))scope=scope.parent;
            if(!scope)throw new InvalidOperationException("Car selector parts have no common parent.");
            var axis=Vector3.ProjectOnPlane(pit.selectedCarText.transform.right,Vector3.up).normalized;
            if(axis.sqrMagnitude<.5f)throw new InvalidOperationException("The car selector is not upright.");
            // Everything in the row right of the car selector. The register and charger are on its left.
            var right=RightOf(station,scope.position,axis);
            // With a free bay beside it, or no terminals there at all, nothing has to make room for the selector.
            bool free=right.Count==0 || right[0].At>.66f;
            float bay=free?.342f:right[0].At;
            if(bay<.2f)throw new InvalidOperationException("The first terminal is "+bay.ToString("0.00")+" m from the car selector.");
            var outlets=new HashSet<Transform>(bare.Select(Cabinet)); float room=0;
            // Pumps across the track need no room in the row. Without room over there, they stay in it.
            var pumped=Modules(station).Where(HasPump).Concat(bare).Distinct().ToList();
            pumped=pumped.OrderBy(m=>Vector3.Dot(m.transform.position-scope.position,axis)).ToList();
            var over=Api.Terminals.PumpsAcross && pumped.Count>0?ServiceTerminalApi.Api.FindPlacesAcross(station,pumped.Count,Mathf.Clamp(Api.Terminals.PumpGap,0,5)):null;
            if(bare.Count>0 && over==null){ ServiceTerminalApi.Api.GetOutletReach(Outlet,out _,out var reach); room=Mathf.Max(0,reach+.05f+.17f-.342f); }
            bool arrange=selector && !free;
            var by=Layout(arrange?bay:0,arrange?Mathf.Clamp(Api.Terminals.FuelGap,0,3):0,right.Select(x=>x.At).ToList(),
                right.Select(x=>arrange?x.Kind:Kind.Fuel).ToList(),right.Select(x=>outlets.Contains(x.Cabinet)?room:0).ToList()).Select(d=>axis*d).ToArray();

            ServiceTerminalApi.TankSelector tank=null; var made=new List<GameObject>(); bool moved=false;
            try
            {
                if(selector)
                {
                    tank=ServiceTerminalApi.Api.CreateTankSelector(station,scope.parent,scope.position+axis*bay,scope.rotation);
                    made.Add(tank.Root);
                }
                moved=true;
                for(int i=0;i<by.Length;i++)Move(right[i].Cabinet,by[i]);
                foreach(var m in bare)
                {
                    made.Add(ServiceTerminalApi.Api.AddOutlet(m,Outlet));
                    Feeds.TakeOwn(m);
                }
                var mark=new GameObject("BetterFuelsApi.Row"); mark.transform.SetParent(scope.parent,false);
                var row=mark.AddComponent<MovedRow>(); row.Moved=right.Select(x=>x.Cabinet).ToArray(); row.By=by;
                if(over!=null)
                {
                    row.Outlets=pumped.Select(ServiceTerminalApi.Api.GetOutlet).ToArray();
                    row.At=row.Outlets.Select(o=>o.localPosition).ToArray(); row.Turn=row.Outlets.Select(o=>o.localRotation).ToArray();
                    for(int i=0;i<over.Length;i++)row.Outlets[i].SetPositionAndRotation(over[i].position,over[i].rotation);
                }
                Crossed.Remove(station); Crossed.Add(station,null);
                if(tank!=null)Attach(station,tank);
                Main.Log("Terminals at "+Locations.Yard(station.transform.position)+": "+string.Join(", ",new[]{tank!=null?"added fluid selector":null,bare.Count>0?"own outlet for "+string.Join(", ",bare.Select(m=>m.name)):null,
                    Api.Terminals.PumpsAcross && pumped.Count>0?over!=null?pumped.Count+" pumps across the track":"no room for pumps across the track":null}.Where(x=>x!=null))
                    +(right.Count==0?"":" (moved right: "+string.Join(", ",right.Select((x,i)=>x.Cabinet.name+" "+Vector3.Dot(by[i],axis).ToString("0.00")))+" m)"));
            }
            catch
            {
                foreach(var row in scope.parent.GetComponentsInChildren<MovedRow>(true).Where(r=>r.Outlets!=null && r.By==by))
                    for(int i=0;i<row.Outlets.Length;i++)if(row.Outlets[i]){ row.Outlets[i].localPosition=row.At[i]; row.Outlets[i].localRotation=row.Turn[i]; }
                foreach(var go in made)if(go){ go.SetActive(false); Object.Destroy(go); }
                foreach(var m in bare){ m.resourceHose=null; Feeds.TakeOwn(m); }
                if(moved)for(int i=0;i<by.Length;i++)Move(right[i].Cabinet,-by[i]);
                throw;
            }
        }
        // Serve a tank selector: fill its screen and follow its knob.
        static void Attach(PitStopStation station,ServiceTerminalApi.TankSelector tank)
        {
            var panel=new Panel{Station=station,Tank=tank}; var pit=station.pitstop;
            Panels.Add(station,panel);
            tank.Turned+=by=>Step(panel,by);
            pit.CarSelected+=()=>Refresh(panel);
            pit.CarEntered+=()=>Refresh(panel);
            pit.CarExited+=()=>Refresh(panel);
            Refresh(panel);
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

        static void Step(Panel p,int by)
        {
            if(!p.Tank.Root)return;
            string refuse=p.Tanks.Count<2?(p.Car?"ONE TANK ONLY":"NO VEHICLE")
                :OilTerminals(p.Station).Any(t=>t.HasBasket)?"PAY OR CANCEL FIRST":null;
            if(refuse!=null){ p.Tank.Refuse(refuse); return; }
            p.Index=((p.Index+by)%p.Tanks.Count+p.Tanks.Count)%p.Tanks.Count;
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
            p.Tank.Text=!p.Car?"NO VEHICLE":p.Tanks.Count==0?SharedTerminal.NoTank.ToUpperInvariant():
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
