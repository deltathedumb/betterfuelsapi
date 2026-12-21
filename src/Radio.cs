using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using DV;
using DV.CabControls;
using DV.Interaction;
using DV.ThingTypes;
using HarmonyLib;
using LocoSim.Implementations;
using LocoSim.Resources;
using TMPro;
using UnityEngine;

namespace BetterFuelsApi
{
    public static partial class Api
    {
        // Opt in to the FUEL DRAIN comms radio mode. fullTankSeconds is how long the trigger must be
        // held to empty a full tank; the most recent call sets it. Call on the Unity main thread,
        // normally from your mod's Load before the world loads.
        public static void EnableRadioDrain(float fullTankSeconds=10)
        {
            if(!Rules.Positive(fullTankSeconds))throw new ArgumentOutOfRangeException(nameof(fullTankSeconds));
            CommsDrain.FullTankSeconds=fullTankSeconds;
            Main.Radio();
        }
    }

    // One drainable store on a car: a custom tank, a fluid reservoir or every native container of one type.
    internal sealed class DrainTarget
    {
        internal string Label,Unit="";
        internal Tank Custom;
        internal FluidReservoir Fluid;
        internal List<ResourceContainer> Containers;
        internal ResourceContainerType Kind;
        bool Matches(ResourceContainer c)=>c!=null && c.resourceType==Kind;
        internal float Amount
        {
            get
            {
                if(Custom!=null)return Custom.Amount;
                if(Fluid!=null)return Fluid.Amount;
                float n=0;
                foreach(var c in Containers)if(Matches(c))n+=c.amountReadOut.Value;
                return n;
            }
        }
        internal float Capacity
        {
            get
            {
                if(Custom!=null)return Custom.Capacity;
                if(Fluid!=null)return Fluid.Capacity;
                float n=0;
                foreach(var c in Containers)if(Matches(c))n+=c.capacity;
                return n;
            }
        }
        // Physical units, as at a drain terminal. Returns the quantity actually withdrawn.
        internal float Remove(float units)
        {
            if(!Rules.Positive(units))return 0;
            if(Custom!=null)return Custom.Consume(units);
            if(Fluid!=null)return Fluid.Consume(units);
            return Draining.RemovePhysical(Containers,Matches,units);
        }
    }

    internal static class CommsDrain
    {
        internal static float FullTankSeconds=10;
        static readonly AccessTools.FieldRef<CommsRadioController,List<ICommsRadioMode>> Modes=
            AccessTools.FieldRefAccess<CommsRadioController,List<ICommsRadioMode>>("allModes");
        static readonly AccessTools.FieldRef<CommsRadioController,HashSet<int>> Disabled=
            AccessTools.FieldRefAccess<CommsRadioController,HashSet<int>>("disabledModeIndices");

        // Same container types a drain terminal accepts, then custom tanks and fluid reservoirs.
        internal static List<DrainTarget> Targets(TrainCar car)
        {
            var list=new List<DrainTarget>();
            if(!car)return list;
            var sim=car.SimController;
            var containers=sim?sim.resourceContainerController?.resourceContainers:null;
            if(containers!=null)
                foreach(var kind in containers.Where(c=>c!=null).Select(c=>c.resourceType).Distinct())
                {
                    ResourceType type;
                    try { type=kind.ConvertToDVResource(); } catch { continue; }
                    if(!Draining.CanDrain(type))continue;
                    var t=new DrainTarget{Containers=containers,Kind=kind,Label=Label(type)};
                    if(t.Capacity>0)list.Add(t);
                }
            foreach(var tank in Api.TanksOf(car))list.Add(new DrainTarget{Custom=tank,Label=tank.Fuel.Name,Unit=tank.Fuel.Unit});
            foreach(var r in Api.ReservoirsOf(car))list.Add(new DrainTarget{Fluid=r,Label=r.Circuit,Unit="L"});
            return list;
        }
        static string Label(ResourceType type)=>type==ResourceType.Fuel?"DIESEL":type==ResourceType.Coal?"COAL":
            type==ResourceType.Oil?"OIL":type==ResourceType.ElectricCharge?"CHARGE":type.ToString().ToUpperInvariant();

        [HarmonyPatch(typeof(CommsRadioController),"Awake")]
        internal static class Inject
        {
            static void Postfix(CommsRadioController __instance)
            {
                try { Attach(__instance,false); }
                catch(Exception e){ Main.WarnOnce("Comms radio drain: "+e); }
            }
        }
        // A dependent mod that opts in after a radio has woken still gets the mode on that radio.
        internal static void AttachLoaded()
        {
            try { foreach(var radio in Resources.FindObjectsOfTypeAll<CommsRadioController>()) Attach(radio,true); }
            catch(Exception e){ Main.WarnOnce("Comms radio drain: "+e.Message); }
        }
        static void Attach(CommsRadioController radio,bool late)
        {
            if(!radio || !radio.gameObject.scene.IsValid())return; // Skip prefab assets.
            var modes=Modes(radio);
            if(modes==null)return; // Awake failed or has not run yet.
            var mode=radio.GetComponent<CommsDrainMode>();
            if(mode && modes.Contains(mode))return;
            var donor=radio.deleteControl;
            if(!donor || !donor.display || !donor.signalOrigin)
            { Main.WarnOnce("Comms radio drain skipped: the radio has no display or signal origin."); return; }
            if(!mode)mode=radio.gameObject.AddComponent<CommsDrainMode>();
            mode.Setup(radio,donor);
            modes.Add(mode);
            // Start has already locked every mode during the restricted tutorial. Match it.
            try { if(late && TutorialHelper.InRestrictedMode)Disabled(radio)?.Add(modes.Count-1); }
            catch(Exception e){ Main.WarnOnce("Comms radio drain tutorial check: "+e.Message); }
        }
    }

    // Point at a locomotive or tender and press to select it. A and B pick a tank or CANCEL.
    // Hold the trigger to drain the chosen tank. Releasing stops at once. Nothing is paid or refunded.
    internal sealed class CommsDrainMode : MonoBehaviour, ICommsRadioMode
    {
        const string Title="FUEL DRAIN";
        const float Range=100;
        static readonly Color Laser=new Color(1f,.5f,0f,1f);
        static readonly Vector3 Pad=new Vector3(.25f,.8f,0);
        // B99 reads these flags at press time. Continuous use reports the release as well as the press.
        static readonly Type VrType=AccessTools.TypeByName("DV.VRTK_Extensions.VRTK_InteractableObject_DV");
        static readonly FieldInfo VrContinuous=VrType==null?null:AccessTools.Field(VrType,"continuousUse");

        CommsRadioController radio;
        CommsRadioCarDeleter donor;
        Transform signalOrigin;
        int carMask;
        GameObject highlighter;
        MeshRenderer highlightRenderer;
        TrainCar highlighted,pointed,selected;
        bool pointedValid;
        List<DrainTarget> targets=new List<DrainTarget>();
        int index;
        bool draining,latched;
        GameObject sound;
        int pressFrame=-1,startFrame=-2;
        ItemBase item;
        bool itemUsed;
        AGrabHandler grab;
        Component vr;
        bool forced,restore,grabWas,vrWas;
        string shown;
        float nextText;

        public ButtonBehaviourType ButtonBehaviour => selected?ButtonBehaviourType.Override:ButtonBehaviourType.Regular;

        internal void Setup(CommsRadioController owner,CommsRadioCarDeleter source)
        {
            radio=owner; donor=source;
            signalOrigin=source.signalOrigin;
            carMask=LayerMask.GetMask("Train_Big_Collider");
            enabled=restore;
        }
        public void OverrideSignalOrigin(Transform origin){ signalOrigin=origin; }
        public Color GetLaserBeamColor()=>Laser;
        public void SetStartingDisplay()
        {
            shown=null;
            Show(Title,"Aim at a locomotive and press to select it","");
        }
        public void Enable()
        {
            Hook();
            Continuous(true);
            pointed=null; pointedValid=false;
        }
        public void Disable()
        {
            Clear();
            Continuous(false);
            shown=null;
        }

        public void OnUse()
        {
            if(!selected)
            {
                if(pointed && pointedValid)Select(pointed);
                return;
            }
            if(draining){ StopDrain(); return; } // Latched one-shot input: the next press stops.
            if(index>=targets.Count){ Cancel(); return; }
            BeginDrain();
        }
        public void OnUpdate()
        {
            if(!selected){ Scan(); return; }
            if(!signalOrigin || (selected.transform.position-signalOrigin.position).sqrMagnitude>Range*Range){ Cancel(); return; }
            if(draining && !latched)
            {
                // A press that did not come from the held trigger (the side button) cannot report a release.
                if(pressFrame!=startFrame)latched=true;
                else if(!itemUsed)StopDrain();
            }
            if(draining)Drain(Time.deltaTime);
            Refresh(false);
        }
        public bool ButtonACustomAction()=>Cycle(-1);
        public bool ButtonBCustomAction()=>Cycle(1);

        bool Cycle(int step)
        {
            if(!selected)return false;
            StopDrain();
            int n=targets.Count+1;
            index=((index+step)%n+n)%n;
            Refresh(true);
            return true;
        }
        void Scan()
        {
            TrainCar car=null;
            if(signalOrigin && Physics.Raycast(signalOrigin.position,signalOrigin.forward,out var hit,Range,carMask))
                car=TrainCar.Resolve(hit.transform);
            if(car==pointed)return;
            pointed=car;
            var found=car?CommsDrain.Targets(car):null;
            pointedValid=found!=null && found.Count>0;
            if(pointedValid)
            {
                Highlight(car,donor.selectionMaterial);
                Play(donor.hoverOverCar);
                Show(Title,car.ID+"\n"+found.Count+(found.Count==1?" tank":" tanks"),"SELECT");
            }
            else
            {
                ClearHighlight();
                SetStartingDisplay();
            }
        }
        void Select(TrainCar car)
        {
            targets=CommsDrain.Targets(car);
            if(targets.Count==0){ Play(donor.warningSound); return; }
            selected=car; index=0;
            car.OnDestroyCar+=SelectedDestroyed;
            Highlight(car,donor.selectionMaterial);
            Play(donor.confirmSound);
            Refresh(true);
        }
        void BeginDrain()
        {
            if(targets[index].Amount<=0){ Play(donor.warningSound); Refresh(true); return; }
            draining=true; latched=false; startFrame=Time.frameCount;
            Silence(); sound=DrainSound(targets[index]) ?? Blowdown.Start(selected);
            Highlight(selected,donor.deleteMaterial);
            Play(donor.confirmSound);
            Refresh(true);
        }
        void StopDrain()
        {
            if(!draining)return;
            draining=latched=false;
            Silence();
            if(selected)Highlight(selected,donor.selectionMaterial);
            Refresh(true);
        }
        void Drain(float dt)
        {
            var t=targets[index];
            float capacity=t.Capacity;
            if(dt<=0 || capacity<=0)return;
            float got=t.Remove(Math.Min(t.Amount,capacity*dt/CommsDrain.FullTankSeconds));
            if(got<=0 || t.Amount<=0)
            {
                StopDrain();
                Play(donor.warningSound);
            }
        }
        void Cancel()
        {
            bool had=selected;
            Clear();
            if(had)Play(donor.cancelSound);
            SetStartingDisplay();
        }
        // Drop the selection and highlight without touching the shared display.
        void Clear()
        {
            draining=latched=false;
            Silence();
            if(!ReferenceEquals(selected,null))selected.OnDestroyCar-=SelectedDestroyed;
            selected=null; targets=new List<DrainTarget>(); index=0;
            pointed=null; pointedValid=false;
            ClearHighlight();
        }
        void Silence(){ if(sound)Destroy(sound); sound=null; }
        // A custom tank's fuel may bring its own drain sound. Everything else uses the blowdown.
        GameObject DrainSound(DrainTarget t)
        {
            var f=t.Custom?.Fuel;
            var clip=FuelAudio.Clip(f,f?.Sounds?.Drain);
            return clip?FuelAudio.Loop(clip,f.Sounds.Volume,selected.transform,new Vector3(0,.5f,selected.Bounds.center.z),null):null;
        }
        void SelectedDestroyed(TrainCar car){ ClearHighlight(); Cancel(); }

        void Refresh(bool force)
        {
            if(!selected || (!force && Time.unscaledTime<nextText))return;
            nextText=Time.unscaledTime+.1f;
            if(index>=targets.Count){ Show(Title,selected.ID+"\nDeselect this vehicle","CANCEL"); return; }
            var t=targets[index];
            float amount=t.Amount,capacity=t.Capacity;
            string content=selected.ID+"\n"+t.Label+" ("+(index+1)+"/"+targets.Count+")\n"+
                Number(amount,capacity)+" / "+Number(capacity,capacity)+(t.Unit.Length>0?" "+t.Unit:"");
            Show(Title,content,draining?"DRAINING":amount>0?"HOLD":"EMPTY");
        }
        static string Number(float value,float scale)=>value.ToString(scale<100?"0.0":"0",CultureInfo.InvariantCulture);
        void Show(string title,string content,string action)
        {
            var key=title+"\u0001"+content+"\u0001"+action;
            if(key==shown || !donor || !donor.display)return;
            shown=key;
            donor.display.SetDisplay(title,content,action,FontStyles.UpperCase);
        }
        void Play(AudioClip clip)
        {
            if(clip && radio)CommsRadioController.PlayAudioFromRadio(clip,radio.transform);
        }

        void Highlight(TrainCar car,Material material)
        {
            if(!car)return;
            if(!highlighter)
            {
                if(!donor || !donor.trainHighlighter)return;
                highlighter=Instantiate(donor.trainHighlighter);
                highlighter.name="BetterFuelsApi drain highlighter";
                highlightRenderer=highlighter.GetComponentInChildren<MeshRenderer>(true);
                highlighter.SetActive(false);
            }
            if(highlightRenderer && material)highlightRenderer.material=material;
            if(highlighted==car && highlighter.activeSelf)return;
            ClearHighlight();
            var t=highlighter.transform;
            var b=car.Bounds;
            var c=car.transform;
            t.localScale=b.size+Pad;
            t.SetPositionAndRotation(c.position+c.up*(t.localScale.y/2)+c.forward*b.center.z,c.rotation);
            highlighter.SetActive(true);
            t.SetParent(c,true);
            highlighted=car;
            car.OnDestroyCar+=HighlightDestroyed;
        }
        void HighlightDestroyed(TrainCar car)=>ClearHighlight();
        void ClearHighlight()
        {
            if(!ReferenceEquals(highlighted,null))highlighted.OnDestroyCar-=HighlightDestroyed;
            highlighted=null;
            if(highlighter){ highlighter.SetActive(false); highlighter.transform.SetParent(null); }
        }

        void Hook()
        {
            if(item || !radio)return;
            item=radio.GetComponent<ItemBase>();
            if(!item)return;
            item.Used+=ItemUsed;
            item.UnUsed+=ItemUnUsed;
        }
        void ItemUsed(){ itemUsed=true; pressFrame=Time.frameCount; }
        void ItemUnUsed()
        {
            itemUsed=false;
            if(!draining)return;
            // A one-shot press reports its release in the same frame. Keep draining until the next press.
            if(Time.frameCount==pressFrame){ latched=true; return; }
            StopDrain();
        }
        void Continuous(bool on)
        {
            if(on)
            {
                restore=enabled=false;
                if(forced || !radio)return;
                grab=radio.GetComponent<AGrabHandler>();
                if(grab){ grabWas=grab.continuousUse; grab.continuousUse=true; }
                vr=VrType!=null?radio.GetComponent(VrType):null;
                if(vr && VrContinuous!=null){ vrWas=(bool)VrContinuous.GetValue(vr); VrContinuous.SetValue(vr,true); }
                forced=true;
                return;
            }
            if(!forced)return;
            // B99 ends a continuous press by checking the flag after the release event. Restore it later.
            if(itemUsed){ restore=enabled=true; return; }
            if(grab)grab.continuousUse=grabWas;
            if(vr && VrContinuous!=null)VrContinuous.SetValue(vr,vrWas);
            forced=restore=enabled=false;
        }
        void Update()
        {
            if(restore && !itemUsed)Continuous(false);
        }
        void OnDestroy()
        {
            if(item){ item.Used-=ItemUsed; item.UnUsed-=ItemUnUsed; }
            if(!ReferenceEquals(selected,null))selected.OnDestroyCar-=SelectedDestroyed;
            if(!ReferenceEquals(highlighted,null))highlighted.OnDestroyCar-=HighlightDestroyed;
            if(highlighter)Destroy(highlighter);
            Silence();
        }
    }

    // The steam locomotives' boiler blowdown sound, looped at the car while the radio drains it.
    internal static class Blowdown
    {
        const string PortId="boiler.BLOWDOWN_FLOW_NORMALIZED";
        static LayeredAudio template;
        static float retry;
        static LayeredAudio Find()
        {
            if(template || Time.realtimeSinceStartup<retry)return template;
            retry=Time.realtimeSinceStartup+30;
            try
            {
                // Car audio prefabs are loaded with the car types, so no steam locomotive needs to be nearby.
                var port=AccessTools.Field(typeof(DV.Simulation.Ports.LayeredAudioPortReader),"portId");
                var audio=AccessTools.Field(typeof(DV.Simulation.Ports.LayeredAudioPortReader),"layeredAudio");
                foreach(var reader in Resources.FindObjectsOfTypeAll<DV.Simulation.Ports.LayeredAudioPortReader>())
                    if(reader && port.GetValue(reader) as string==PortId && audio.GetValue(reader) is LayeredAudio la && la && la.layers!=null)
                    { template=la; break; }
                if(!template)Main.WarnOnce("No blowdown sound found. The radio drain stays silent.");
            }
            catch(Exception e){ Main.WarnOnce("Blowdown sound: "+e.Message); }
            return template;
        }
        internal static GameObject Start(TrainCar car)
        {
            var la=Find();
            if(!la || !car)return null;
            var go=new GameObject("BetterFuelsApi.DrainSound");
            try
            {
                go.transform.SetParent(car.transform,false);
                var b=car.Bounds;
                go.transform.localPosition=new Vector3(0,.5f,b.center.z); // Low on the car, mid-length.
                foreach(var layer in la.layers)
                {
                    var clip=layer?.clips?.FirstOrDefault(c=>c);
                    if(!clip)continue;
                    var tpl=layer.source;
                    var src=go.AddComponent<AudioSource>();
                    src.clip=clip; src.loop=true; src.playOnAwake=false; src.dopplerLevel=0;
                    src.outputAudioMixerGroup=tpl&&tpl.outputAudioMixerGroup?tpl.outputAudioMixerGroup:la.audioMixerGroup;
                    src.spatialBlend=tpl?tpl.spatialBlend:1;
                    src.rolloffMode=tpl?tpl.rolloffMode:AudioRolloffMode.Logarithmic;
                    src.minDistance=tpl?tpl.minDistance:2; src.maxDistance=tpl?tpl.maxDistance:60;
                    if(tpl && tpl.rolloffMode==AudioRolloffMode.Custom)
                        src.SetCustomCurve(AudioSourceCurveType.CustomRolloff,tpl.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
                    // The sound of a fully open blowdown valve.
                    float v=layer.volumeCurve!=null && layer.volumeCurve.length>0?layer.volumeCurve.Evaluate(1):1;
                    src.volume=Mathf.Clamp01(v);
                    src.pitch=layer.usePitchCurve && layer.pitchCurve!=null && layer.pitchCurve.length>0?Mathf.Clamp(layer.pitchCurve.Evaluate(1),.5f,2):1;
                    src.time=UnityEngine.Random.value*clip.length*.9f;
                    src.Play();
                }
                return go;
            }
            catch(Exception e){ Main.WarnOnce("Blowdown sound: "+e.Message); UnityEngine.Object.Destroy(go); return null; }
        }
    }
}
