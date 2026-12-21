using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using DV.CabControls;
using DV.CabControls.Spec;
using DV.CashRegister;
using DV.ThingTypes;
using UnityEngine;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    internal sealed class GroupCabinet : MonoBehaviour { internal string Group; }

    // 0.3.0: a new fuel group (a Group that is not dv.*, for example fuel oil) has no original terminal to share.
    // Each yard that sells one of its grades gets one cabinet for the whole group: a copy of an original terminal,
    // placed one bay beyond the end of the row away from the register. It uses the service point's vehicle
    // selector and register and fills the vehicle's own tank for that grade. With two or more grades it gets
    // a selector knob like the original terminals.
    internal static class GroupCabinets
    {
        internal static bool Wanted;
        static readonly ConditionalWeakTable<PitStopStation,Dictionary<string,GameObject>> Built=new ConditionalWeakTable<PitStopStation,Dictionary<string,GameObject>>();
        static readonly HashSet<(int,string)> Failed=new HashSet<(int,string)>();
        static float rescan;

        internal static IEnumerable<string> GroupsAt(string yard)=>
            Api.Fuels.Values.Where(f=>f.Dedicated && !Rules.Stock.ContainsKey(f.Group) && f.OfferedAt(yard))
                .Select(f=>f.Group).Distinct().OrderBy(g=>g,StringComparer.Ordinal);

        internal static void Tick()
        {
            if(!PlayerManager.PlayerTransform || Time.realtimeSinceStartup<rescan)return;
            rescan=Time.realtimeSinceStartup+10;
            foreach(var station in Object.FindObjectsOfType<PitStopStation>())
            {
                if(!station || !station.isActiveAndEnabled || !station.pitstop || !station.locoResourceModules
                    || station.GetComponentInParent<CreatedStop>())continue;
                var yard=Locations.Yard(station.pitstop.transform.position);
                if(string.IsNullOrEmpty(yard))continue;
                var built=Built.GetValue(station,_=>new Dictionary<string,GameObject>());
                foreach(var group in GroupsAt(yard))
                {
                    if(built.TryGetValue(group,out var go) && go)continue;
                    var key=(station.GetInstanceID(),group);
                    if(Failed.Contains(key))continue;
                    try { built[group]=Install(station,group,yard); }
                    catch(Exception e){ Failed.Add(key); Main.WarnOnce("Cabinet for "+group+" at "+yard+": "+e.Message); }
                }
            }
        }

        static ResourceType Slot(FuelType f)=>
            f.Cabinet!=null?(ResourceType)Enum.Parse(typeof(ResourceType),f.Cabinet):f.GroupInfo?.CabinetTemplate??ResourceType.Fuel;
        static bool Original(LocoResourceModule m)=>m && !m.GetComponentInParent<GroupCabinet>();
        static Transform Lever(LocoResourceModule m)=>
            m.GetComponentsInChildren<ControlSpec>(true).FirstOrDefault(c=>c is Lever || c is Rotary)?.transform;

        // The smallest subtree holding this terminal's own module, lever, gauge, lamp and label, and nothing
        // that belongs to another terminal, the register or the service point.
        static Transform Scope(LocoResourceModule m,PitStopStation station,CashRegisterWithModules register)
        {
            var lever=Lever(m)??throw new InvalidOperationException("Template terminal has no valve lever.");
            var need=new List<Transform>{m.transform,lever};
            if(m.indicator)need.Add(m.indicator.transform);
            if(m.lamp)need.Add(m.lamp.transform);
            if(m.resourceTypeText)need.Add(m.resourceTypeText.transform);
            var scope=lever;
            while(scope && need.Any(t=>!t.IsChildOf(scope)))scope=scope.parent;
            if(!scope)throw new InvalidOperationException("Template terminal parts have no common parent.");
            var p=station.pitstop;
            bool foreign=scope.GetComponentsInChildren<LocoResourceModule>(true).Any(x=>x!=m)
                || p.transform.IsChildOf(scope) || (p.selectorKnob && p.selectorKnob.transform.IsChildOf(scope))
                || station.transform.IsChildOf(scope) || register.transform.IsChildOf(scope)
                || (register.buyButtonGO && register.buyButtonGO.transform.IsChildOf(scope));
            if(foreign)throw new InvalidOperationException("Template terminal shares its object with other station parts.");
            return scope;
        }

        static GameObject Install(PitStopStation station,string group,string yard)
        {
            var grades=Knobs.Plan(group,yard).ToList();
            if(grades.Count==0)throw new InvalidOperationException("No grades offered.");
            var first=grades[0];
            var slot=Slot(first);
            var originals=station.locoResourceModules.resourceModules.Where(Original).ToList();
            var source=originals.FirstOrDefault(m=>m.resourceType==slot)??originals.FirstOrDefault(m=>m.resourceType==ResourceType.Oil)
                ??originals.FirstOrDefault()??throw new InvalidOperationException("Service point has no terminal to copy.");
            var register=CashRegisterBase.allCashRegisters.OfType<CashRegisterWithModules>()
                .FirstOrDefault(r=>r && r.registerModules!=null && r.registerModules.Contains(source))
                ??throw new InvalidOperationException("No register serves the template terminal.");
            var scope=Scope(source,station,register);
            var face=source.resourceTypeText?source.resourceTypeText.transform:source.transform;
            var axis=Vector3.ProjectOnPlane(face.right,Vector3.up).normalized;
            if(axis.sqrMagnitude<.5f)throw new InvalidOperationException("Template terminal is not upright.");

            // Positions along the row of every terminal at this station, cabinets included.
            float X(Component c)=>Vector3.Dot((c is LocoResourceModule lm && lm.resourceTypeText?lm.resourceTypeText.transform:c.transform).position-face.position,axis);
            var xs=station.locoResourceModules.resourceModules.Where(m=>m).Select(X).OrderBy(x=>x).ToList();
            var gaps=new List<float>();
            for(int i=1;i<xs.Count;i++) if(xs[i]-xs[i-1]>.25f)gaps.Add(xs[i]-xs[i-1]);
            float bay;
            if(gaps.Count>0){ gaps.Sort(); bay=gaps[gaps.Count/2]; }
            else
            {
                float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
                foreach(var r in scope.GetComponentsInChildren<Renderer>(true))
                    if(r.enabled)foreach(var x in new[]{r.bounds.min,r.bounds.max}){ var d=Vector3.Dot(x-face.position,axis); lo=Mathf.Min(lo,d); hi=Mathf.Max(hi,d); }
                bay=float.IsInfinity(lo)?1:hi-lo+.15f;
            }
            bool left=X(register)>(xs[0]+xs[xs.Count-1])/2;
            float target=left?xs[0]-bay:xs[xs.Count-1]+bay;

            var copy=Locations.InactiveClone(scope,scope.parent);
            try
            {
                copy.name="BetterFuelsApi.Cabinet."+group;
                copy.AddComponent<GroupCabinet>().Group=group;
                Locations.CleanControls(copy);
                Knobs.OwnHoverZones(copy,scope);
                copy.transform.position=scope.position+axis*target;
                var module=copy.GetComponentInChildren<LocoResourceModule>(true);
                var stop=new Stop{Id="cabinet."+group+"."+yard,Fuel=first.Id,Template=slot.ToString(),Yard=yard,Equipment="platform",Offset=new float[]{0,0,0}};
                var ctx=new StopContext{Definition=stop,Station=station,Register=register,Terminal=module};
                Models.Detach(module,ctx,copy.transform);
                module.resourceType=source.resourceType;
                copy.SetActive(true);
                foreach(var spec in copy.GetComponentsInChildren<ControlSpec>(true))
                {
                    if(!spec.gameObject.activeInHierarchy || spec.GetComponent<ControlImplBase>())continue;
                    ControlsInstantiatorBase.Instance.Spawn(spec);
                }
                // Join the live station and register the way their own OnEnable would have.
                station.locoResourceModules.resourceModules=station.locoResourceModules.resourceModules.Concat(new[]{module}).ToArray();
                register.registerModules=register.registerModules.Concat(new CashRegisterModule[]{module}).ToArray();
                module.OnResourceBought+=AccessTools.MethodDelegate<Action<CarPitStopParametersBase,ResourceType,float>>(
                    AccessTools.Method(typeof(PitStopStation),"UpdateParameter"),station);
                module.OnUnitsToBuyChanged+=AccessTools.MethodDelegate<Action>(AccessTools.Method(typeof(CashRegisterWithModules),"OnUnitsToBuyChanged"),register);
                new Binding(ctx,true);
                module.ConnectTo(station);
                if(station.pitstop.IsOccupied && station.pitstop.SelectedCar)
                    AccessTools.Method(typeof(PitStopStation),"OnCarPitStopSelected").Invoke(station,null);
                Main.Log("Added "+group+" cabinet ("+grades.Count+" grade"+(grades.Count==1?"":"s")+") at "+yard);
                return copy;
            }
            catch{ copy.SetActive(false); Object.Destroy(copy); throw; }
        }
    }
}
