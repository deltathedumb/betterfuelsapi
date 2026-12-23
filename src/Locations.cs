using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using UnityEngine;
using DV;
using DV.CashRegister;
using DV.CabControls;
using DV.CabControls.Spec;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    internal sealed class CreatedStop : MonoBehaviour { }
    internal static class Locations
    {
        sealed class Template
        {
            internal Transform Root;
            internal PitStopStation Source;
            internal GameObject Snapshot;
            internal Vector3 Pivot => Source.pitstop.transform.position;
            internal bool Matches(Stop s) => Source.locoResourceModules.resourceModules.Any(m=>m && m.resourceType==s.Slot);
        }
        sealed class Placed
        {
            internal Stop Def;
            internal PitStopStation Source;
            internal GameObject Root;
        }
        static readonly List<Template> Templates=new List<Template>();
        static readonly List<Placed> Active=new List<Placed>();
        static readonly Dictionary<string,string> LastError=new Dictionary<string,string>();
        internal static string Status(Stop s)
        {
            int n=Active.Count(x=>x.Def==s && x.Root);
            return n>0?n+" live":LastError.TryGetValue(s.Id,out var e)?e:"Waiting for a matching service point";
        }
        internal static Vector3 V(float[] v)=>new Vector3(v[0],v[1],v[2]);
        internal static string Vec(Vector3 v)=>string.Format(CultureInfo.InvariantCulture,"[{0:F3}, {1:F3}, {2:F3}]",v.x,v.y,v.z);
        static string PathOf(Transform t,Transform until=null)
        {
            var names=new Stack<string>();
            while(t && t!=until){names.Push(t.name);t=t.parent;}
            return string.Join("/",names);
        }
        internal static string Yard(Vector3 at)
        {
            if(StationController.allStations==null)return "";
            var near=StationController.allStations.Where(x=>x&&x.stationInfo!=null).OrderBy(x=>(x.transform.position-at).sqrMagnitude).FirstOrDefault();
            return near?near.stationInfo.YardID:"";
        }
        static bool Building;
        [HarmonyPatch(typeof(PitStopStation),"OnEnable")]
        internal static class Capture
        {
            static void Prefix(PitStopStation __instance)
            {
                if(Building || Api.Stops.Count==0) return;
                try { Remember(__instance); } catch(Exception e) { Main.WarnOnce("Capture: "+e.Message); }
            }
        }

        // Use the smallest subtree containing a complete service point. Never clone a whole yard.
        internal static Transform FindRoot(PitStopStation station)
        {
            var pit=station.pitstop;
            var mods=station.locoResourceModules.resourceModules;
            var need=new List<Transform>{pit.transform,station.locoResourceModules.transform,pit.selectorKnob.transform,
                pit.manualServiceText.transform,pit.selectedCarText.transform,pit.locoInRangeText.transform,
                pit.locoInPitStopServiceAllowedLamp.transform,pit.locoInPitStopServiceForbidenLamp.transform};
            foreach(var m in mods)
            {
                need.Add(m.transform); need.Add(m.indicator.transform);need.Add(m.lamp.transform);
                need.Add(m.resourceTypeText.transform);
                if(m.receiverRaycastOrigin) need.Add(m.receiverRaycastOrigin);
                if(m.resourceHose)
                {
                    need.Add(m.resourceHose.transform);
                    if(m.resourceHose.startAttachedTo) need.Add(m.resourceHose.startAttachedTo.transform);
                }
            }
            for(var root=station.transform;root;root=root.parent)
            {
                if(root==WorldMover.OriginShiftParent || root.GetComponent<StationController>())break;
                if(need.Any(t=>!t.IsChildOf(root))) continue;
                var register=root.GetComponentsInChildren<CashRegisterWithModules>(true).FirstOrDefault(r=>mods.All(m=>r.registerModules.Contains(m)));
                if(!register || !register.buyButtonGO.transform.IsChildOf(root)||!register.cancelButtonGO.transform.IsChildOf(root)) continue;
                if(root.GetComponentsInChildren<PitStopStation>(true).Length!=1 || root.GetComponentsInChildren<PitStop>(true).Length!=1
                    || root.GetComponentsInChildren<CashRegisterBase>(true).Length!=1 || root.GetComponentInChildren<StationController>(true)
                    || root.GetComponentInChildren<TrainCar>(true) || root.GetComponentsInChildren<Transform>(true).Length>4500)break;
                return root;
            }
            throw new Exception("No isolated service-point subtree at "+PathOf(station.transform));
        }
        internal static GameObject InactiveClone(Transform root,Transform parent)
        {
            var stage=new GameObject("BetterFuelsApi staging");
            stage.SetActive(false);
            stage.transform.SetParent(parent,false);
            try
            {
                var copy=Object.Instantiate(root.gameObject,stage.transform,false);
                // Sound sources that already ran carry an entity link, and the copy adds its own when it wakes.
                foreach(var c in copy.GetComponentsInChildren<MonoBehaviour>(true))
                    if(c && c.GetType().Name=="DVConvertToEntity")Object.DestroyImmediate(c);
                copy.SetActive(false);
                copy.transform.SetParent(parent,false);
                return copy;
            }
            finally{Object.Destroy(stage);}
        }
        // A control specification creates its own runtime joint and implementation in Awake.
        // A late snapshot may already have those generated components on it.
        internal static void CleanControls(GameObject copy)
        {
            foreach(var spec in copy.GetComponentsInChildren<ControlSpec>(true))
            {
                var impl=spec.GetComponent<ControlImplBase>();
                if(!impl) continue;
                bool rotary=impl is RotaryBase || impl is LeverBase;
                bool button=impl is ButtonBase;
                foreach(var item in spec.GetComponents<Component>())
                {
                    if(!item)continue;
                    var name=item.GetType().Name;
                    if(item==impl || name.StartsWith("GrabHandler") || name=="RotaryAmplitudeChecker" ||
                        (rotary && (name=="SteppedJoint"||name=="HingeJointAngleFix"||name=="RotaryAudio"||name=="LeverAudio"||item is HingeJoint)) ||
                        (button && item is ConfigurableJoint))
                        Object.DestroyImmediate(item);
                }
                if(rotary || (spec is DV.CabControls.Spec.Button b && b.createRigidbody))
                {
                    var rb=spec.GetComponent<Rigidbody>();
                    if(rb)Object.DestroyImmediate(rb);
                }
            }
        }
        static void Remember(PitStopStation source)
        {
            if(!source || !source.pitstop || !source.locoResourceModules || source.GetComponentInParent<CreatedStop>()
                || Templates.Any(x=>x.Source==source))return;
            foreach(var m in source.locoResourceModules.resourceModules)if(m)Feeds.Reset(m);
            var t=new Template{Source=source};
            if(!Api.Stops.Values.Any(t.Matches))return;
            t.Root=FindRoot(source);
            t.Snapshot=InactiveClone(t.Root,t.Root.parent);
            try
            {
                // Cabinets added for new groups are not part of the template.
                var extra=t.Snapshot.GetComponentsInChildren<GroupCabinet>(true);
                if(extra.Length>0)
                {
                    foreach(var c in extra)Object.DestroyImmediate(c.gameObject);
                    var st=t.Snapshot.GetComponentInChildren<PitStopStation>(true);
                    st.locoResourceModules.resourceModules=st.locoResourceModules.resourceModules.Where(x=>x).ToArray();
                    foreach(var r in t.Snapshot.GetComponentsInChildren<CashRegisterWithModules>(true))
                        r.registerModules=r.registerModules.Where(x=>x).ToArray();
                }
                FluidSelector.Strip(t.Snapshot);
                ServiceTerminalApi.Api.RemoveCopiedKnobs(t.Snapshot);
                CleanControls(t.Snapshot);
            }
            catch {Object.Destroy(t.Snapshot); throw;}
            t.Snapshot.name="BetterFuelsApi inactive template";
            t.Snapshot.AddComponent<CreatedStop>();
            Templates.Add(t);
        }
        static float rescan;
        internal static void Tick()
        {
            if(Api.Stops.Count==0 && Templates.Count==0) return;
            Active.RemoveAll(x=>!x.Root);
            Templates.RemoveAll(x=>{
                if(x.Source && x.Snapshot) return false;
                if(x.Snapshot)Object.Destroy(x.Snapshot);return true;
            });
            if(Api.Stops.Count==0 || !PlayerManager.PlayerTransform || !WorldMover.OriginShiftParent)return;
            if (Time.realtimeSinceStartup>=rescan)
            {
                rescan=Time.realtimeSinceStartup+15;
                foreach(var src in Object.FindObjectsOfType<PitStopStation>())
                    try{ Remember(src); }catch(Exception e){Main.WarnOnce(e.Message);}
            }
            foreach(var s in Api.Stops.Values.ToArray())
            {
                if(!s.Native && Api.GetFuel(s.Fuel)==null){LastError[s.Id]="Unknown fuel "+s.Fuel;continue;}
                if(s.Factory!=null && !Api.Models.ContainsKey(s.Factory)){LastError[s.Id]="Unknown model "+s.Factory;continue;}
                foreach(var t in Templates.ToArray())
                {
                    if(!t.Source || !t.Root || !t.Matches(s) || !t.Source.gameObject.activeInHierarchy) continue;
                    if(Active.Any(x=>x.Def==s && (s.Absolute!=null||x.Source==t.Source)))continue;
                    if(s.SourceContains!=null && PathOf(t.Root).IndexOf(s.SourceContains,StringComparison.OrdinalIgnoreCase)<0) continue;
                    if(s.Yard!=null && !string.Equals(s.Yard,Yard(t.Pivot),StringComparison.OrdinalIgnoreCase)) continue;
                    if(s.SourceNear!=null && Vector3.Distance(V(s.SourceNear),t.Pivot-WorldMover.currentMove)>s.SourceRadius)continue;
                    if(Failed.Contains((s.Id,t.Source.GetInstanceID())))continue;
                    try{ Building=true; Spawn(t,s); }
                    catch(Exception e){ LastError[s.Id]=e.Message; Failed.Add((s.Id,t.Source.GetInstanceID()));Main.WarnOnce(s.Id+": "+e); }
                    finally{Building=false;}
                }
            }
        }
        static readonly HashSet<(string,int)> Failed=new HashSet<(string,int)>();
        static void Spawn(Template t,Stop s)
        {
            var anchor=t.Source.pitstop.transform;
            var desired=s.Absolute==null ? anchor.position+anchor.rotation*V(s.Offset) : V(s.Absolute)+WorldMover.currentMove;
            var rotation=s.Absolute==null ? anchor.rotation*Quaternion.Euler(0,s.Yaw,0) : Quaternion.Euler(0,s.Yaw,0);
            var root=InactiveClone(t.Snapshot.transform,s.Absolute==null?t.Root.parent:WorldMover.OriginShiftParent);
            try
            {
                root.name="BetterFuelsApi."+s.Id;
                var station=root.GetComponentInChildren<PitStopStation>(true);
                var pit=station.pitstop.transform;
                var register=root.GetComponentInChildren<CashRegisterWithModules>(true);
                var all=station.locoResourceModules.resourceModules;
                var module=all.First(x=>x.resourceType==s.Slot);
                if(!pit.IsChildOf(root.transform)||!module.transform.IsChildOf(root.transform)||!register.registerModules.Contains(module))
                    throw new Exception("Invalid terminal links");
                root.transform.rotation=rotation*Quaternion.Inverse(pit.rotation)*root.transform.rotation;
                root.transform.position+=desired-pit.position;
                var ctx=new StopContext{Definition=s,Station=station,Register=register,Terminal=module};
                if(!s.KeepOtherModules)
                {
                    foreach(var m in all) if(m!=module)
                    {
                        Models.Detach(m,ctx,root.transform);
                        Models.HideBranch(m.transform,ctx,root.transform);
                        m.enabled=false;
                    }
                    station.locoResourceModules.resourceModules=new[]{module};
                    register.registerModules=new CashRegisterModule[]{module};
                }
                Models.Install(ctx,root.transform);
                foreach(var path in s.Hide)
                {
                    var part=root.transform.Find(path);
                    if(!part)throw new Exception("Hide path missing: "+path);
                    if(Models.Protected(part,ctx)||station.locoResourceModules.resourceModules.Any(m=>m.transform.IsChildOf(part)))
                        throw new Exception("Cannot hide native control: "+path);
                    part.gameObject.SetActive(false);
                }
                new Binding(ctx);
                root.SetActive(true);
                Active.Add(new Placed{Def=s,Source=t.Source,Root=root});
                Api.Created(ctx);
                Main.Log("Placed "+s.Id+" at "+Vec(pit.position-WorldMover.currentMove));
            }
            catch{root.SetActive(false); Object.Destroy(root);throw;}
        }
        internal static string Report()
        {
            if (!PlayerManager.PlayerTransform) return "No loaded world";
            var b=new StringBuilder();
            b.AppendLine("Absolute coordinates at PitStop pivot. Paths below each root are relative.");
            foreach(var l in Globals.G.Types.generalLicenses) if(l)b.AppendLine("general:"+l.id);
            foreach(var l in Globals.G.Types.jobLicenses) if(l)b.AppendLine("job:"+l.id);
            foreach(var car in Object.FindObjectsOfType<TrainCar>()) if(car.carLivery && (car.transform.position-PlayerManager.PlayerTransform.position).sqrMagnitude<40000)
                b.AppendLine(car.ID+"   "+car.carLivery.id);
            foreach(var station in Object.FindObjectsOfType<PitStopStation>())
            {
                if(station.GetComponentInParent<CreatedStop>())continue;
                try
                {
                    var pit=station.pitstop.transform;
                    b.AppendLine(Yard(pit.position)+" "+Vec(pit.position-WorldMover.currentMove)+" yaw "+pit.eulerAngles.y+" "+PathOf(station.transform));
                    var root=FindRoot(station);
                    b.AppendLine("Root "+PathOf(root));
                    foreach(var m in station.locoResourceModules.resourceModules)b.AppendLine(m.resourceType+" "+PathOf(m.transform,root)+" local to pivot "+Vec(Quaternion.Inverse(pit.rotation)*(m.transform.position-pit.position)));
                    foreach(var item in root.GetComponentsInChildren<Transform>(true)) b.AppendLine("  "+PathOf(item,root));
                }catch(Exception e){b.AppendLine(e.Message);}
            }
            return b.ToString();
        }
    }
}
