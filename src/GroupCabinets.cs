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
    internal sealed class GroupCabinet : MonoBehaviour { internal string Group,Hose; }

    // 0.3.0: a new fuel group (a Group that is not dv.*, for example fuel oil) has no original terminal to share.
    // Each yard that sells one of its grades gets one cabinet for the whole group: a copy of an original terminal,
    // placed at the end of the row away from the register, clear of the diesel pump. It uses the service point's
    // vehicle selector and register and fills the vehicle's own tank for that grade. With two or more grades it
    // gets a selector knob like the original terminals. FuelFeedSetup decides its equipment. A hose is the one
    // already at the service point, or a separate one with its own pump if the group names one or there is none to
    // share. A spout fuel goes to the yard's coal or water tower and shares its spout. Lever-only has neither.
    internal static class GroupCabinets
    {
        internal static bool Wanted;
        static readonly ConditionalWeakTable<PitStopStation,Dictionary<string,GameObject>> Built=new ConditionalWeakTable<PitStopStation,Dictionary<string,GameObject>>();
        static readonly HashSet<(int,string)> Failed=new HashSet<(int,string)>();
        static float rescan;
        const float Gap=.002f;   // Between two cabinets in the game's own rows.

        internal static IEnumerable<string> GroupsAt(string yard)=>
            Api.Fuels.Values.Where(f=>f.Dedicated && !Rules.Stock.ContainsKey(f.Group) && f.OfferedAt(yard))
                .Select(f=>f.Group).Distinct().OrderBy(g=>g,StringComparer.Ordinal);

        internal static void Tick()
        {
            if(!PlayerManager.PlayerTransform || Time.realtimeSinceStartup<rescan)return;
            rescan=Time.realtimeSinceStartup+10;
            foreach(var place in Object.FindObjectsOfType<PitStopStation>()
                .Where(s=>s && s.isActiveAndEnabled && s.pitstop && s.locoResourceModules && !s.GetComponentInParent<CreatedStop>())
                .GroupBy(s=>Locations.Yard(s.pitstop.transform.position)??""))
            {
                var yard=place.Key;
                if(yard=="")continue;
                foreach(var group in GroupsAt(yard))
                    foreach(var station in Sites(place.ToList(),group,yard,out var slot))
                    {
                        var built=Built.GetValue(station,_=>new Dictionary<string,GameObject>());
                        if(built.TryGetValue(group,out var go) && go)continue;
                        var key=(station.GetInstanceID(),group);
                        if(Failed.Contains(key))continue;
                        try { built[group]=Install(station,group,yard,slot); }
                        catch(Exception e){ Failed.Add(key); Main.WarnOnce("Cabinet for "+group+" at "+yard+": "+e.Message); }
                    }
            }
        }
        // The service points in a yard that get this group's cabinet, and the terminal to copy. The first grade decides.
        static List<PitStopStation> Sites(List<PitStopStation> all,string group,string yard,out ResourceType slot)
        {
            var first=Knobs.Plan(group,yard).First();
            var look=slot=Slot(first);
            if(Api.GetFuelFeed(first.Id,null)==FuelFeed.Spout)
            {
                if(look!=ResourceType.Coal && look!=ResourceType.Water)look=Feeds.Default(first.Unit)==FuelFeed.Spout?ResourceType.Coal:ResourceType.Water;
                var towers=all.Where(s=>Originals(s).Any(m=>m.resourceType==look && Feeds.HasSpout(m))).ToList();
                if(towers.Count>0){ slot=look; return towers; }
                Main.WarnOnce(group+" needs a spout and "+yard+" has no "+look.ToString().ToLowerInvariant()+" tower. Sell it at another yard, or choose another FuelFeed.");
            }
            // The main service point. A yard with only towers uses those.
            var main=all.Where(s=>Originals(s).Any(m=>!Feeds.HasSpout(m))).ToList();
            return main.Count>0?main:all;
        }
        static IEnumerable<LocoResourceModule> Originals(PitStopStation s)=>s.locoResourceModules.resourceModules.Where(Original);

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

        // Whether any grade, or any vehicle's own setting for one, connects this group with a hose.
        static bool WantsHose(string group,List<FuelType> grades)=>grades.Any(f=>Api.GetFuelFeed(f.Id,null)==FuelFeed.Hose)
            || Api.CarFeeds.Values.SelectMany(d=>d.Values).Any(x=>x.Feed==FuelFeed.Hose && (x.Key==group || grades.Any(f=>f.Id==x.Key)));

        // Connect the terminal to the hose its fuel uses. True when that needed a pump of its own.
        static bool EquipHose(LocoResourceModule module,PitStopStation station,FuelType first,LayeredAudio sound)
        {
            bool electric=first.Kind=="electric";
            var from=Feeds.HoseAt(station,electric,Feeds.HoseId(first));
            if(!from){ AddHose(module,electric?ResourceType.ElectricCharge:ResourceType.Fuel,sound); return true; }
            module.resourceHose=Feeds.Hose(from);
            module.hoseSocketTag=from.hoseSocketTag;
            module.plugConnectionAudioLayered=sound;
            return false;
        }
        // A copy of the game's diesel hose and pump, or the charging cable and its box, on this terminal.
        static void AddHose(LocoResourceModule module,ResourceType type,LayeredAudio sound)
        {
            // A loaded prefab is untouched. Otherwise use a live terminal whose plug hasn't been carried off.
            var donor=Resources.FindObjectsOfTypeAll<LocoResourceModule>()
                .Where(m=>m && m!=module && m.resourceType==type && Original(m) && !m.GetComponentInParent<CreatedStop>())
                .Select(m=>(Module:m,Hose:Feeds.Hose(m))).Where(x=>x.Hose && x.Hose.transform.IsChildOf(x.Module.transform))
                .OrderBy(x=>x.Module.gameObject.scene.IsValid()?1:0).ThenBy(x=>x.Hose.Socket && x.Hose.Socket.transform.IsChildOf(x.Module.transform)?0:1).FirstOrDefault();
            if(!donor.Module)throw new InvalidOperationException("No "+type+" terminal with a hose to copy.");
            var addon=donor.Hose.transform;
            while(addon.parent!=donor.Module.transform)addon=addon.parent;
            var hose=Locations.InactiveClone(addon,module.transform);
            hose.transform.localPosition=donor.Module.transform.InverseTransformPoint(addon.position);
            hose.transform.localRotation=Quaternion.Inverse(donor.Module.transform.rotation)*addon.rotation;
            Locations.CleanControls(hose);
            module.resourceHose=hose.GetComponentInChildren<PluggableObject>(true);
            module.hoseSocketTag=donor.Module.hoseSocketTag;
            module.plugConnectionAudioLayered=sound;
            hose.SetActive(true);
        }

        // Extent of a cabinet along the row. Lamp glare is a metre wide and the hose hangs loose, so neither counts.
        static (float Lo,float Hi) Width(Transform cabinet,Vector3 origin,Vector3 axis)
        {
            float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
            foreach(var mf in cabinet.GetComponentsInChildren<MeshFilter>(true))
            {
                if(!mf.sharedMesh)continue;
                bool counts=true;
                for(var x=mf.transform;counts && x && x!=cabinet;x=x.parent)
                    counts=x.gameObject.activeSelf && !x.GetComponent<LampControl>() && !x.GetComponent<PluggableObject>() && !x.GetComponent<PropHose>();
                if(!counts)continue;
                var b=mf.sharedMesh.bounds;
                for(int i=0;i<8;i++)
                {
                    var corner=b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                    float d=Vector3.Dot(mf.transform.TransformPoint(corner)-origin,axis);
                    lo=Mathf.Min(lo,d); hi=Mathf.Max(hi,d);
                }
            }
            if(lo>hi){ float at=Vector3.Dot(cabinet.position-origin,axis); return (at-.17f,at+.17f); }
            return (lo,hi);
        }

        static GameObject Install(PitStopStation station,string group,string yard,ResourceType slot)
        {
            var grades=Knobs.Plan(group,yard).ToList();
            if(grades.Count==0)throw new InvalidOperationException("No grades offered.");
            var first=grades[0];
            var originals=Originals(station).ToList();
            var source=originals.FirstOrDefault(m=>m.resourceType==slot)??originals.FirstOrDefault(m=>m.resourceType==ResourceType.Oil)
                ??originals.FirstOrDefault()??throw new InvalidOperationException("Service point has no terminal to copy.");
            var register=CashRegisterBase.allCashRegisters.OfType<CashRegisterWithModules>()
                .FirstOrDefault(r=>r && r.registerModules!=null && r.registerModules.Contains(source))
                ??throw new InvalidOperationException("No register serves the template terminal.");
            var scope=Scope(source,station,register);
            var face=source.resourceTypeText?source.resourceTypeText.transform:source.transform;
            var axis=Vector3.ProjectOnPlane(face.right,Vector3.up).normalized;
            if(axis.sqrMagnitude<.5f)throw new InvalidOperationException("Template terminal is not upright.");

            // The space taken by every terminal in the row, cabinets and pumps included.
            var row=station.locoResourceModules.resourceModules.Where(m=>m && FluidSelector.InLine(m,FluidSelector.Cabinet(m),scope.position,axis)).Select(FluidSelector.Cabinet).Distinct()
                .Select(c=>Width(c,scope.position,axis)).ToList();
            foreach(var pump in station.locoResourceModules.resourceModules.Where(m=>m).Select(FluidSelector.LoosePump).Where(p=>p).Distinct())
            {
                var off=Vector3.ProjectOnPlane(pump.position-scope.position,Vector3.up); off-=axis*Vector3.Dot(off,axis);
                if(off.sqrMagnitude<1)row.Add(Width(pump,scope.position,axis));
            }
            float lowest=row.Min(x=>x.Lo),highest=row.Max(x=>x.Hi);
            bool left=Vector3.Dot(register.transform.position-scope.position,axis)>(lowest+highest)/2;

            Feeds.Reset(source);
            var copy=Locations.InactiveClone(scope,scope.parent);
            try
            {
                copy.name="BetterFuelsApi.Cabinet."+group;
                ServiceTerminalApi.Api.RemoveCopiedKnobs(copy);
                var tag=copy.AddComponent<GroupCabinet>(); tag.Group=group; tag.Hose=Feeds.HoseId(first);
                Locations.CleanControls(copy);
                ServiceTerminalApi.Api.OwnHoverZones(copy,scope);
                var module=copy.GetComponentInChildren<LocoResourceModule>(true);
                var ray=module.receiverRaycastOrigin; float reach=module.receiverRaycastLength;
                var rayFx=(module.raycastStartFlowEffects,module.raycastStopFlowEffects,module.raycastFlowingEffects);
                var raySound=module.raycastConnectionAudioLayered;
                var hoseSound=module.plugConnectionAudioLayered?module.plugConnectionAudioLayered:module.flowAudioLayered;
                var stop=new Stop{Id="cabinet."+group+"."+yard,Fuel=first.Id,Template=slot.ToString(),Yard=yard,Equipment="platform",Offset=new float[]{0,0,0}};
                var ctx=new StopContext{Definition=stop,Station=station,Register=register,Terminal=module};
                Models.Detach(module,ctx,copy.transform);
                module.resourceType=source.resourceType;
                if(ray && reach>0)
                {
                    // The tower's own spout and water or coal effects, which stand outside the terminal.
                    module.receiverRaycastOrigin=source.receiverRaycastOrigin; module.receiverRaycastLength=reach;
                    (module.raycastStartFlowEffects,module.raycastStopFlowEffects,module.raycastFlowingEffects)=rayFx;
                    module.raycastConnectionAudioLayered=raySound;
                }
                bool hose=WantsHose(group,grades),pump=hose && EquipHose(module,station,first,hoseSound);
                if(!hose && !ray)module.flowAudioLayered=hoseSound;
                // Stand it against the end of the row, by its own width and the pump's.
                copy.transform.position=scope.position;
                var own=Width(copy.transform,scope.position,axis);
                copy.transform.position+=axis*(left?lowest-Gap-own.Hi:highest+Gap-own.Lo);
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
                Main.Log("Added "+group+" cabinet ("+grades.Count+" grade"+(grades.Count==1?"":"s")+", "+(pump?"own hose":hose?"shared hose":ray?"spout":"lever only")+") at "+yard);
                return copy;
            }
            catch{ copy.SetActive(false); Object.Destroy(copy); throw; }
        }
    }
}
