using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using DV;
using DV.CabControls.Spec;
using DV.CabControls;
using DV.ThingTypes;
using UnityEngine;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    public sealed partial class SharedTerminal
    {
        // Pending additions on the same vehicle and physical container are mutually exclusive.
        internal static bool Conflict(LocoResourceModule m,PitStopStation station,int index)
        {
            if(index<0 || !station || !station.locoResourceModules || Binding.Modules.TryGetValue(m,out _))return false;
            var self=Api.GetSharedTerminal(m);
            var group=self?.SelectedCircuit;
            foreach(var other in station.locoResourceModules.resourceModules)
            {
                if(!other || ReferenceEquals(other,m) || other.resourceType!=m.resourceType || Binding.Modules.TryGetValue(other,out _))continue;
                var t=Api.GetSharedTerminal(other);
                if(t?.SelectedCircuit!=group)continue;
                var rows=Rows(other);
                if(index<rows.Count && rows[index].unitsToBuy>0)return true;
            }
            return false;
        }
        // Yard grades are sold under the same price, capacity and car checks a fixed cabinet used.
        internal bool CheckDedicatedOrder()
        {
            if(!Guarded)return true;
            if(!WithinStock())return false;
            var rows=Rows(Module);
            var pit=Station.pitstop;
            var cars=CarsAtPit(pit);
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                if(row.unitsToBuy==0)continue;
                if(i>=cars.Count || !row.car || !ReferenceEquals(cars[i],row.car) || row.car.preventService ||
                    !Rules.Positive(row.unitsToBuy) || !Rules.NonNegative(row.TotalPrice) ||
                    row.pricePerUnit!=Quote(BasePrice,Api.GetFuel(SelectedId)) || Conflict(Module,Station,i))return false;
                if(SelectedCircuit!=null)continue; // Checked in PrepareFluidOrder.
                var p=pit.GetCarParameters(i);
                if(!p || !p.GetCarPitStopParameters().TryGetValue(Module.resourceType,out var level)
                    || row.unitsToBuy>level.maxValue-level.value)return false;
            }
            return true;
        }
    }

    // 0.3.0: grades assigned to a yard share the original terminal and hose. A selector knob,
    // cloned from the service point's own car selector, sits directly to the right of each terminal's
    // lever pivot block and steps through the standard resource and the grades offered at that yard.
    internal static class Knobs
    {
        sealed class Knob
        {
            internal SharedTerminal Terminal;
            internal GameObject Root;
            internal SteppedJoint Joint;
            internal AudioClip Error;
        }
        static readonly ConditionalWeakTable<LocoResourceModule,Knob> Installed=new ConditionalWeakTable<LocoResourceModule,Knob>();
        static readonly ConditionalWeakTable<LocoResourceModule,object> Failed=new ConditionalWeakTable<LocoResourceModule,object>();

        // Yard grades a terminal of this group offers at this yard, in knob order after the standard resource.
        internal static IEnumerable<FuelType> Plan(string group,string yard) =>
            Api.GetFuelGroup(group).Where(f=>f.OfferedAt(yard)).OrderBy(f=>f.Id,StringComparer.Ordinal);
        internal static void Tick()
        {
            if(!PlayerManager.PlayerTransform)return;
            foreach(var t in Api.SharedTerminals)
            {
                var m=t.Module;
                if(!m.isActiveAndEnabled || !t.Station || !t.Station.pitstop)continue;
                if(Installed.TryGetValue(m,out var knob))
                {
                    if(!knob.Root){ Installed.Remove(m); continue; }
                    if(!knob.Joint)Bind(knob);
                    continue;
                }
                if(Failed.TryGetValue(m,out _) || !t.Choices.Skip(1).Any(id=>Api.GetFuel(id)?.Dedicated==true))continue;
                try { Install(t); }
                catch(Exception e)
                {
                    Failed.Add(m,null);
                    Main.WarnOnce("Selector knob at "+t.Yard+" "+m.name+": "+e.Message);
                }
            }
        }

        static Vector3 Frame(Vector3 d,Transform face)=>
            new Vector3(Vector3.Dot(face.right,d),Vector3.Dot(face.up,d),Vector3.Dot(face.forward,d));
        static IEnumerable<Vector3> Corners(Transform t,Bounds b)
        {
            for(int i=0;i<8;i++)
            {
                var p=b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                yield return t?t.TransformPoint(p):p; // A null transform means world-space bounds.
            }
        }
        // Extent of a renderer in the panel frame (x along the row, y up, z into the panel).
        static bool Box(Renderer r,Transform face,Vector3 origin,out Vector3 min,out Vector3 max)
        {
            min=Vector3.positiveInfinity;max=Vector3.negativeInfinity;
            var mf=r.GetComponent<MeshFilter>();
            var points=mf && mf.sharedMesh && !r.isPartOfStaticBatch ? Corners(mf.transform,mf.sharedMesh.bounds) :
                Corners(null,r.bounds);
            foreach(var p in points){var q=Frame(p-origin,face);min=Vector3.Min(min,q);max=Vector3.Max(max,q);}
            return min.x<=max.x;
        }

        static void Install(SharedTerminal t)
        {
            var m=t.Module;
            var pit=t.Station.pitstop;
            var source=pit.selectorKnob;
            if(!source)throw new InvalidOperationException("The service point has no selector knob to copy.");
            var face=m.resourceTypeText ? m.resourceTypeText.transform : throw new InvalidOperationException("Terminal has no label.");
            var lever=m.GetComponentsInChildren<ControlSpec>(true).FirstOrDefault(c=>c is Lever || c is Rotary);
            if(!lever)throw new InvalidOperationException("Terminal has no valve lever.");
            // Cabinet scope: the lowest ancestor of the lever that also holds the terminal's gauge.
            var scope=lever.transform;
            while(scope.parent && !(m.indicator && m.indicator.transform.IsChildOf(scope)))scope=scope.parent;
            var pivot=Frame(lever.transform.position-face.position,face);
            // The pivot block is the smallest fixed mesh around the lever pivot.
            Vector3 blockMin=pivot-new Vector3(.04f,.04f,.04f),blockMax=pivot+new Vector3(.04f,.04f,.04f);
            float best=float.PositiveInfinity;
            foreach(var r in scope.GetComponentsInChildren<Renderer>(true))
            {
                if(!r.enabled || r.transform.IsChildOf(lever.transform) || !Box(r,face,face.position,out var a,out var b))continue;
                var size=b-a;
                if(size.x>.6f || size.y>.6f || size.z>.6f)continue;
                bool around=pivot.x>=a.x-.03f && pivot.x<=b.x+.03f && pivot.y>=a.y-.03f && pivot.y<=b.y+.03f && pivot.z>=a.z-.03f && pivot.z<=b.z+.03f;
                float volume=size.x*size.y*size.z;
                if(around && volume<best){best=volume;blockMin=a;blockMax=b;}
            }
            if(float.IsPositiveInfinity(best))Main.WarnOnce("No pivot block mesh found at "+m.name+". Using the lever pivot.");
            if(source.GetComponentsInChildren<ControlSpec>(true).Any(c=>c.colliderGameObjects!=null &&
                c.colliderGameObjects.Any(go=>go && !go.transform.IsChildOf(source.transform))))
                throw new InvalidOperationException("The selector knob uses colliders outside its own object.");

            var copy=Locations.InactiveClone(source.transform,scope);
            try
            {
                copy.name="BetterFuelsApi.Selector."+m.name;
                Locations.CleanControls(copy);
                var zones=OwnHoverZones(copy,source.transform);
                var k=copy.transform;
                var panel=pit.selectedCarText?pit.selectedCarText.transform:pit.transform;
                k.rotation=face.rotation*(Quaternion.Inverse(panel.rotation)*source.transform.rotation);
                var ps=scope.lossyScale;var ss=source.transform.lossyScale;
                k.localScale=new Vector3(ss.x/ps.x,ss.y/ps.y,ss.z/ps.z);
                k.position=face.position;
                Vector3 kMin=Vector3.positiveInfinity,kMax=Vector3.negativeInfinity;
                foreach(var r in copy.GetComponentsInChildren<Renderer>(true))
                    if(!zones.Any(z=>r.transform.IsChildOf(z)) && Box(r,face,k.position,out var a,out var b)){kMin=Vector3.Min(kMin,a);kMax=Vector3.Max(kMax,b);}
                if(kMin.x>kMax.x)throw new InvalidOperationException("The selector knob has no visible mesh.");
                // Sit just right of the block (as the player faces the terminal), level with its centre,
                // and mount flush with its back face.
                var at=new Vector3(blockMax.x+.01f-kMin.x,(blockMin.y+blockMax.y-kMin.y-kMax.y)/2,blockMax.z-kMax.z);
                k.position=face.position+face.right*at.x+face.up*at.y+face.forward*at.z;
                copy.SetActive(true);
                foreach(var spec in copy.GetComponentsInChildren<ControlSpec>(true))
                {
                    if(!spec.gameObject.activeInHierarchy || spec.GetComponent<ControlImplBase>())continue;
                    ControlsInstantiatorBase.Instance.Spawn(spec);
                    if(!spec.GetComponent<ControlImplBase>())throw new InvalidOperationException("Could not create the knob control.");
                }
                var knob=new Knob{Terminal=t,Root=copy,Error=pit.errorSound};
                Installed.Add(m,knob);
                Bind(knob);
                Main.Log("Added "+(t.Choices.Count()-1)+"-grade selector at "+t.Yard+" "+m.name);
            }
            catch{ copy.SetActive(false); Object.Destroy(copy); throw; }
        }
        // A control's mouse hover zone (nonVrStaticInteractionArea) usually sits outside the knob model, so a
        // plain clone would keep pointing at the station selector's zone and take it over. Give every cloned
        // control its own copy of the zone, parented to the knob at the same offset, so it moves with the model.
        internal static List<Transform> OwnHoverZones(GameObject copy,Transform source)
        {
            var zones=new List<Transform>();
            foreach(var spec in copy.GetComponentsInChildren<ControlSpec>(true))
            {
                var field=AccessTools.Field(spec.GetType(),"nonVrStaticInteractionArea");
                if(field==null || !(field.GetValue(spec) is Component area) || !area)continue;
                if(area.transform.IsChildOf(copy.transform)){ zones.Add(area.transform); continue; }
                var zone=Object.Instantiate(area.gameObject,copy.transform,false);
                zone.name=area.gameObject.name;
                zone.SetActive(false);
                var t=zone.transform;
                t.localPosition=source.InverseTransformPoint(area.transform.position);
                t.localRotation=Quaternion.Inverse(source.rotation)*area.transform.rotation;
                var a=area.transform.lossyScale;var b=source.lossyScale;
                t.localScale=new Vector3(a.x/b.x,a.y/b.y,a.z/b.z);
                // Drop runtime state copied from the live zone so the new control can initialise it.
                foreach(var c in zone.GetComponentsInChildren<Component>(true))
                    if(c && c.GetType().Name=="GOActiveDetector")Object.DestroyImmediate(c);
                var own=zone.GetComponent(area.GetType());
                var handler=AccessTools.Field(area.GetType(),"grabHandler");
                if(own && handler!=null)handler.SetValue(own,null);
                field.SetValue(spec,own);
                zones.Add(t);
            }
            return zones;
        }
        // The rotary implementation adds its stepped joint during initialisation, a frame or more later.
        static void Bind(Knob k)
        {
            var joint=k.Root.GetComponentInChildren<SteppedJoint>(true);
            if(!joint)return;
            k.Joint=joint;
            joint.PositionChanged+=args=>Step(k,args.delta);
        }
        static void Step(Knob k,float delta)
        {
            var t=k.Terminal;
            if(delta==0 || !k.Root || Api.GetSharedTerminal(t.Module)!=t)return;
            int dir=delta>0?1:-1;
            var list=t.Choices.ToList();
            int n=list.Count;
            if(n<2)return;
            int at=Math.Max(0,list.IndexOf(t.SelectedId));
            string reason=null;
            // Skip grades this vehicle or player cannot take, so every notch lands on something usable.
            for(int i=1;i<n;i++)
                if(t.TrySelect(list[((at+dir*i)%n+n)%n],out reason))return;
            if(k.Error)AudioSource.PlayClipAtPoint(k.Error,k.Root.transform.position);
            // The game rewrites the status line every frame, so the Screen patch keeps the reason up for a few seconds.
            t.Notice=(reason??"Nothing else to select").ToUpperInvariant();
            t.NoticeUntil=Time.time+4;
            Main.Log("Selector at "+t.Yard+" "+t.Module.name+" did not change: "+(reason??"no other choice")+" (choices: "+string.Join(", ",list)+")");
        }

        [HarmonyPatch(typeof(LocoResourceModule),"SetUnitsToBuy")]
        internal static class OrderGuard
        {
            static bool Prefix(LocoResourceModule __instance,ref float __0,PitStopStation ___pitStopStation)
            {
                if(__0<=0 || !___pitStopStation || __0<=__instance.UnitsToBuy)return true;
                var t=Api.GetSharedTerminal(__instance);
                if(t==null)return true;
                int row=___pitStopStation.pitstop.SelectedIndex;
                if((t.Guarded && Api.MissingLicense(t.SelectedId)!=null) || SharedTerminal.Conflict(__instance,___pitStopStation,row))return false;
                // A limited grade cannot be ordered beyond what the yard has on hand.
                var stock=t.Stock;
                if(stock.HasValue)
                {
                    var room=stock.Value-t.Ordered(row);
                    if(__0>room)__0=room;
                    if(__0<=__instance.UnitsToBuy)return false;
                }
                return true;
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateStatusText")]
        internal static class Screen
        {
            static void Postfix(LocoResourceModule __instance)
            {
                var t=Api.GetSharedTerminal(__instance);
                if(t==null || !t.Station)return;
                if(t.Notice!=null && Time.time<t.NoticeUntil){ __instance.statusText.text=t.Notice; return; }
                if(!t.Station.pitstop.IsOccupied)return;
                if(t.Guarded && Api.MissingLicense(t.SelectedId)!=null)__instance.statusText.text="LOCKED";
                else if(SharedTerminal.Incompatible.Is(__instance))return;
                else if(t.Stock is float stock && stock<1 && t.Ordered(-1)<=0)__instance.statusText.text="OUT OF STOCK";
                else if(SharedTerminal.Conflict(__instance,t.Station,t.Station.pitstop.SelectedIndex))__instance.statusText.text="OTHER ORDER";
            }
        }
    }
}
