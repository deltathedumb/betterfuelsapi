using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DV.CabControls;
using DV.CabControls.Spec;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // A selector knob beside a terminal's lever: a copy of the car selector's own knob, to the right of the lever's
    // pivot block. The lever keeps working as before. Add one with Api.AddKnob, or give a TerminalDef Options.
    public sealed class TerminalKnob
    {
        public LocoResourceModule Module { get; internal set; }
        public GameObject Root { get; internal set; }
        internal AudioClip Error;
        internal string Notice;
        internal float NoticeUntil;
        // Say on the terminal's screen why it can't be changed, with the game's error sound.
        public void Refuse(string reason)
        {
            if(Error && Root)AudioSource.PlayClipAtPoint(Error,Root.transform.position);
            Notice=string.IsNullOrEmpty(reason)?null:reason.ToUpperInvariant(); NoticeUntil=Time.time+4;
        }
    }
    // On the knob. The game adds its stepped joint a frame or more after the control is made.
    internal sealed class KnobPart : MonoBehaviour
    {
        internal Action<int> Turned;
        SteppedJoint joint;
        void Update()
        {
            if(Turned==null){ enabled=false; return; }   // A copy of a knob, which belongs to nothing.
            if(joint)return;
            joint=GetComponentInChildren<SteppedJoint>(true);
            if(joint)joint.PositionChanged+=args=>
            {
                if(args.delta==0 || !this)return;
                try { Turned(args.delta>0?1:-1); } catch(Exception e){ Main.WarnOnce("Knob "+name+": "+e); }
            };
        }
    }

    internal static class Knobs
    {
        static readonly ConditionalWeakTable<LocoResourceModule,TerminalKnob> all=new ConditionalWeakTable<LocoResourceModule,TerminalKnob>();
        internal static TerminalKnob Of(LocoResourceModule m)=>!ReferenceEquals(m,null) && all.TryGetValue(m,out var k) && k.Root?k:null;

        static Vector3 Frame(Vector3 d,Transform face)=>new Vector3(Vector3.Dot(face.right,d),Vector3.Dot(face.up,d),Vector3.Dot(face.forward,d));
        // Extent of a renderer in the panel's frame: x along the row, y up, z into the panel.
        static bool Box(Renderer r,Transform face,Vector3 origin,out Vector3 min,out Vector3 max)
        {
            min=Vector3.positiveInfinity; max=Vector3.negativeInfinity;
            var mf=r.GetComponent<MeshFilter>();
            bool own=mf && mf.sharedMesh && !r.isPartOfStaticBatch;
            var b=own?mf.sharedMesh.bounds:r.bounds;
            for(int i=0;i<8;i++)
            {
                var p=b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                var q=Frame((own?mf.transform.TransformPoint(p):p)-origin,face);
                min=Vector3.Min(min,q); max=Vector3.Max(max,q);
            }
            return min.x<=max.x;
        }

        internal static TerminalKnob Add(LocoResourceModule m,PitStop pit,Action<int> turned)
        {
            if(Of(m)!=null)throw new InvalidOperationException("This terminal already has a knob.");
            var source=pit?pit.selectorKnob:null;
            if(!source)throw new InvalidOperationException("The service point has no selector knob to copy.");
            var face=m.resourceTypeText?m.resourceTypeText.transform:throw new InvalidOperationException("Terminal has no label.");
            var lever=m.GetComponentsInChildren<ControlSpec>(true).FirstOrDefault(c=>c is Lever || c is Rotary);
            if(!lever)throw new InvalidOperationException("Terminal has no valve lever.");
            // The cabinet: the lowest ancestor of the lever that also holds the terminal's gauge.
            var scope=lever.transform;
            while(scope.parent && !(m.indicator && m.indicator.transform.IsChildOf(scope)))scope=scope.parent;
            var pivot=Frame(lever.transform.position-face.position,face);
            // The pivot block is the smallest fixed mesh around the lever's pivot.
            Vector3 blockMin=pivot-new Vector3(.04f,.04f,.04f),blockMax=pivot+new Vector3(.04f,.04f,.04f);
            float best=float.PositiveInfinity;
            foreach(var r in scope.GetComponentsInChildren<Renderer>(true))
            {
                if(!r.enabled || r.transform.IsChildOf(lever.transform) || !Box(r,face,face.position,out var a,out var b))continue;
                var size=b-a;
                if(size.x>.6f || size.y>.6f || size.z>.6f)continue;
                bool around=pivot.x>=a.x-.03f && pivot.x<=b.x+.03f && pivot.y>=a.y-.03f && pivot.y<=b.y+.03f && pivot.z>=a.z-.03f && pivot.z<=b.z+.03f;
                float volume=size.x*size.y*size.z;
                if(around && volume<best){ best=volume; blockMin=a; blockMax=b; }
            }
            if(source.GetComponentsInChildren<ControlSpec>(true).Any(c=>c.colliderGameObjects!=null && c.colliderGameObjects.Any(go=>go && !go.transform.IsChildOf(source.transform))))
                throw new InvalidOperationException("The selector knob uses colliders outside its own object.");

            var copy=Templates.Clone(source,scope);
            try
            {
                copy.name="ServiceAPI.Knob."+m.name;
                Templates.Clean(copy);
                var zones=OwnHoverZones(copy,source.transform);
                var k=copy.transform;
                var panel=pit.selectedCarText?pit.selectedCarText.transform:pit.transform;
                k.rotation=face.rotation*(Quaternion.Inverse(panel.rotation)*source.transform.rotation);
                Vector3 ps=scope.lossyScale,ss=source.transform.lossyScale;
                k.localScale=new Vector3(ss.x/ps.x,ss.y/ps.y,ss.z/ps.z);
                k.position=face.position;
                Vector3 kMin=Vector3.positiveInfinity,kMax=Vector3.negativeInfinity;
                foreach(var r in copy.GetComponentsInChildren<Renderer>(true))
                    if(!zones.Any(z=>r.transform.IsChildOf(z)) && Box(r,face,k.position,out var a,out var b)){ kMin=Vector3.Min(kMin,a); kMax=Vector3.Max(kMax,b); }
                if(kMin.x>kMax.x)throw new InvalidOperationException("The selector knob has no visible mesh.");
                // Just right of the block as the player faces the terminal, level with its centre and flush with its back.
                var at=new Vector3(blockMax.x+.01f-kMin.x,(blockMin.y+blockMax.y-kMin.y-kMax.y)/2,blockMax.z-kMax.z);
                k.position=face.position+face.right*at.x+face.up*at.y+face.forward*at.z;
                var knob=new TerminalKnob{Module=m,Root=copy,Error=pit.errorSound};
                copy.AddComponent<KnobPart>().Turned=turned;
                copy.SetActive(true);
                foreach(var spec in copy.GetComponentsInChildren<ControlSpec>(true))
                {
                    if(!spec.gameObject.activeInHierarchy || spec.GetComponent<ControlImplBase>())continue;
                    ControlsInstantiatorBase.Instance.Spawn(spec);
                    if(!spec.GetComponent<ControlImplBase>())throw new InvalidOperationException("Could not create the knob control.");
                }
                all.Remove(m); all.Add(m,knob);
                return knob;
            }
            catch{ copy.SetActive(false); Object.Destroy(copy); throw; }
        }
        // Take knobs out of a copied terminal or stop. They still answer to the terminal they were made for.
        internal static void Strip(GameObject copy)
        {
            foreach(var k in copy.GetComponentsInChildren<KnobPart>(true))if(k)Object.DestroyImmediate(k.gameObject);
        }
        // A control's mouse hover zone (nonVrStaticInteractionArea) usually sits outside its model, so a plain copy would
        // keep pointing at the original's zone and take it over. Give every copied control its own zone, at the same
        // offset and moving with it.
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
                Vector3 a=area.transform.lossyScale,b=source.lossyScale;
                t.localScale=new Vector3(a.x/b.x,a.y/b.y,a.z/b.z);
                // Drop what the live zone picked up, so the new control can set it up.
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

        // A refusal stays on the screen for a few seconds. The game writes its own status there every frame.
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateStatusText")]
        internal static class Screen
        {
            [HarmonyPriority(Priority.Last)]
            static void Postfix(LocoResourceModule __instance)
            {
                if(all.TryGetValue(__instance,out var k) && k.Notice!=null && Time.time<k.NoticeUntil)__instance.statusText.text=k.Notice;
            }
        }

        // ---- Terminals with Options ----
        internal static void AddOptions(BuiltTerminal t,PitStop pit)
        {
            if(t.Terminal.Options==null)return;
            Add(t.Module,pit,by=>Turn(t,by));
        }
        // The next option that can be chosen, so every notch lands on something usable.
        static void Turn(BuiltTerminal t,int by)
        {
            var all=t.Terminal.Options; int n=all.Length,at=Array.IndexOf(all,t.Option); string why=null;
            for(int i=1;i<n;i++)
                if(t.Choose(all[((at+by*i)%n+n)%n],out why))return;
            Of(t.Module)?.Refuse(why);
        }
    }
}
