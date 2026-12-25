using FuelType = ServiceAPI.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using DV.Simulation.Ports;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // How a fuel changes the engine sound of the vehicle burning it. Every combustible fuel changes it
    // automatically from its energy and power against the standard fuel. Set fields here to override that.
    public sealed class EngineSound
    {
        public float? Pitch;     // Multiplies the pitch of the engine layers. 0.5 to 2. Omit for the automatic value.
        public float? Volume;    // Multiplies the volume of the engine layers. 0 to 2. Omit for the automatic value.
        public string Loop;      // Optional extra loop (sound ID or .ogg/.wav path) that follows the engine's loudness.
        public float LoopVolume=1;
        public string[] Ports;   // Audio port IDs to change, exact, or "component." for all of a component. Omit for the defaults.
        internal void Check()
        {
            if(Pitch.HasValue && !(Pitch>=.5f && Pitch<=2))throw new ArgumentException("EngineSound Pitch must be 0.5 to 2");
            if(Volume.HasValue && !(Volume>=0 && Volume<=2))throw new ArgumentException("EngineSound Volume must be 0 to 2");
            if(!(LoopVolume>=0 && LoopVolume<=2))throw new ArgumentException("EngineSound LoopVolume must be 0 to 2");
            if(Loop!=null && (string.IsNullOrWhiteSpace(Loop) || Loop.Length>200))throw new ArgumentException("Invalid EngineSound Loop");
            if(Ports!=null && Ports.Any(string.IsNullOrWhiteSpace))throw new ArgumentException("Invalid EngineSound Ports");
        }
    }

    public static partial class Api
    {
        // Automatic engine sound changes for fuels without explicit EngineSound values. On by default.
        public static void SetAutomaticEngineSounds(bool on){ EngineSounds.Automatic=on; EngineSounds.Dirty=true; }
        // The pitch and volume multipliers a fuel applies to engine sound at full strength.
        public static (float Pitch,float Volume) GetEngineSoundEffect(FuelType f)=>EngineSounds.Effect(f);
    }

    internal static class EngineSounds
    {
        internal static bool Automatic=true, Dirty;
        // The B99 sounds that come from combustion, read from the game's loco audio prefabs:
        // de.RPM_NORMALIZED drives Engine_Layered, EnginePiston_Layered, Engine_Idle and Engine_Throttling;
        // de.FUEL_CONSUMPTION_NORMALIZED drives EnginePiston_Layered and Engine_Throttling;
        // firebox.COMBUSTION_RATE_NORMALIZED drives the steam Fire_Layered; exhaust.AIR_FLOW drives WindFirebox_Layered.
        // Left alone: the starter (de.IGNITION_IN_PROGRESS), engine brake, traction motors, fluid coupler,
        // compressors, whistle, horn and the steam mechanism, chest and cylinder sounds.
        internal static readonly string[] DefaultPorts={"de.RPM_NORMALIZED","de.FUEL_CONSUMPTION_NORMALIZED","firebox.COMBUSTION_RATE_NORMALIZED","exhaust.AIR_FLOW"};
        const string SaveKey="net.pixelateddream.BetterFuelsApi.engineFuel";

        // Units in each basket row of a native terminal before delivery, for the share tracker.
        [ThreadStatic] static List<(TrainCar car,float before,float units)> pending;
        internal static bool Active;
        // Sand is remembered too, for Sanding. It never counts as engine fuel.
        static bool Tracked(string group)=>group=="dv.diesel" || group=="dv.coal" || group=="dv.sand";
        internal static void BeforeDelivery(SharedTerminal t)
        {
            pending=null;
            if(!Active || t==null || !t.Native || !Tracked(t.Group))return;
            pending=new List<(TrainCar,float,float)>();
            foreach(var row in SharedTerminal.RowsOf(t.Module))
            {
                if(row.unitsToBuy<=0 || !row.car)continue;
                float before=0;
                var p=row.car.GetComponent<CarPitStopParametersBase>();
                if(p && p.GetCarPitStopParameters().TryGetValue(t.Module.resourceType,out var level))before=level.value;
                pending.Add((row.car,before,row.unitsToBuy));
            }
        }
        internal static void Clear(){ pending=null; }
        internal static void AfterDelivery(SharedTerminal t)
        {
            var list=pending; pending=null;
            if(list==null || t==null)return;
            var id=t.SelectedId==t.DefaultId?null:t.SelectedId;
            foreach(var (car,before,units) in list)Delivered(car,t.Group,id,before,units);
        }

        internal static (float,float) Effect(FuelType f)=>f==null?(1f,1f):f.EngineSoundEffect();

        // Which grade fills each native tank. One dominant grade per tank and its share of the contents.
        sealed class Share { internal string Id; internal float Part; }
        static readonly ConditionalWeakTable<TrainCar,Dictionary<string,Share>> Native=new ConditionalWeakTable<TrainCar,Dictionary<string,Share>>();
        internal static void Delivered(TrainCar car,string group,string id,float before,float units)
        {
            if(!car || units<=0 || !Tracked(group))return;
            var map=Native.GetValue(car,_=>new Dictionary<string,Share>());
            map.TryGetValue(group,out var s);
            float after=Mathf.Max(before,0)+units;
            float old=s==null||before<=.001f?0:s.Part*before/after, incoming=units/after;
            if(id==null){ if(s!=null)s.Part=old; }
            else if(s!=null && s.Id==id)s.Part=old+incoming;
            else if(incoming>=old)map[group]=s=new Share{Id=id,Part=incoming};
            else s.Part=old;
            if(map.TryGetValue(group,out s) && s.Part<.02f)map.Remove(group);
            Dirty=true;
            FuelEffects.Refresh(car);
        }
        static Share Read(TrainCar car,string group)=>
            car && Native.TryGetValue(car,out var map) && map.TryGetValue(group,out var s)?s:null;

        // The grade in this vehicle's own tank for a group and its share, or null for the standard resource.
        internal static (FuelType,float) Grade(TrainCar car,string group)
        { var s=Read(car,group); var f=s==null?null:Api.GetFuel(s.Id); return f==null?(null,0):(f,s.Part); }

        // The fuel driving this vehicle's engine and its share. Custom tanks first, then native tanks,
        // then a coupled tender's coal for a steam locomotive.
        internal static (FuelType,float) Current(TrainCar car)
        {
            Tank best=null;
            foreach(var t in Api.TanksOf(car))
                if(t.Fuel.Combustible && t.Amount>0 && (best==null || t.Amount>best.Amount))best=t;
            if(best!=null)return (best.Fuel,1);
            Share top=null;
            if(car && Native.TryGetValue(car,out var map))
                foreach(var kv in map) if(kv.Key!="dv.sand" && (top==null || kv.Value.Part>top.Part))top=kv.Value;
            if(top==null && car)
                foreach(var c in new[]{car.frontCoupler,car.rearCoupler})
                {
                    var other=c?c.coupledTo?.train:null;
                    var s=Read(other,"dv.coal");
                    if(s!=null && (top==null || s.Part>top.Part))top=s;
                }
            return top==null?(null,0):(Api.GetFuel(top.Id),top.Part);
        }

        sealed class Engine
        {
            internal LayeredAudioPortReader Reader;
            internal LayeredAudio Audio;
            internal TrainCar Car;
            internal float[] BasePitch;
            internal string FuelId;
            internal float Part=-1, Volume=1, Level, LoopVolume, Pitch=1;
            internal AudioSource Loop;
        }
        static readonly Dictionary<LayeredAudioPortReader,Engine> Engines=new Dictionary<LayeredAudioPortReader,Engine>();
        static readonly ConditionalWeakTable<LayeredAudio,Engine> ByAudio=new ConditionalWeakTable<LayeredAudio,Engine>();
        static readonly AccessTools.FieldRef<LayeredAudioPortReader,LayeredAudio> ReaderAudioField=AccessTools.FieldRefAccess<LayeredAudioPortReader,LayeredAudio>("layeredAudio");
        static LayeredAudio ReaderAudio(LayeredAudioPortReader r){ var a=ReaderAudioField(r); return a?a:null; }
        static readonly AccessTools.FieldRef<TrainAudio,TrainCar> AudioCar=AccessTools.FieldRefAccess<TrainAudio,TrainCar>("car");

        static bool Matches(string port,FuelType f)
        {
            if(string.IsNullOrEmpty(port))return false;
            // A full port ID matches exactly. An entry ending in "." matches every port of that component.
            foreach(var p in f?.EngineSoundPorts??DefaultPorts)
                if(p.EndsWith(".")?port.StartsWith(p,StringComparison.OrdinalIgnoreCase):string.Equals(port,p,StringComparison.OrdinalIgnoreCase))return true;
            return false;
        }

        internal static void Tick()
        {
            foreach(var e in Engines.Values.ToArray())
            {
                if(!e.Reader || !e.Audio || !e.Car){ Remove(e); continue; }
                var (f,part)=Current(e.Car);
                if(!Dirty && f?.Id==e.FuelId && Math.Abs(part-e.Part)<.01f)continue;
                Apply(e,f,part);
            }
            Dirty=false;
        }
        static void Apply(Engine e,FuelType f,float part)
        {
            e.FuelId=f?.Id; e.Part=part;
            bool on=f!=null && Matches(e.Reader.portId,f);
            var (p,v)=on?Effect(f):(1f,1f);
            p=Mathf.Lerp(1,p,part); v=Mathf.Lerp(1,v,part);
            var layers=e.Audio.layers;
            for(int i=0;i<layers.Length && i<e.BasePitch.Length;i++)
                if(layers[i]!=null)layers[i].startPitch=e.BasePitch[i]*p;
            e.Volume=v; e.Pitch=p;
            // One extra loop per vehicle, on its first matching engine layer set.
            bool wantLoop=on && f.EngineSound?.Loop!=null && !Engines.Values.Any(x=>x!=e && x.Car==e.Car && x.Loop);
            var clip=wantLoop?FuelAudio.Clip(f,f.EngineSound.Loop):null;
            if(!clip){ if(e.Loop)Object.Destroy(e.Loop); e.Loop=null; if(wantLoop)e.FuelId=null; }
            else
            {
                if(!e.Loop)
                {
                    e.Loop=e.Audio.gameObject.AddComponent<AudioSource>();
                    var src=e.Audio.layers.Select(l=>l?.source).FirstOrDefault(s=>s);
                    e.Loop.loop=true; e.Loop.playOnAwake=false; e.Loop.dopplerLevel=0;
                    if(src){ e.Loop.spatialBlend=src.spatialBlend; e.Loop.rolloffMode=src.rolloffMode; e.Loop.minDistance=src.minDistance; e.Loop.maxDistance=src.maxDistance; }
                    else { e.Loop.spatialBlend=1; e.Loop.maxDistance=300; }
                    if(e.Audio.audioMixerGroup)e.Loop.outputAudioMixerGroup=e.Audio.audioMixerGroup;
                }
                if(e.Loop.clip!=clip){ e.Loop.clip=clip; e.Loop.time=UnityEngine.Random.value*clip.length*.9f; e.Loop.Play(); }
                e.LoopVolume=f.EngineSound.LoopVolume*part;
            }
            try { e.Audio.RefreshVolumeAndPitch(); } catch {}
            Follow(e);
        }
        static void Follow(Engine e)
        {
            if(!e.Loop)return;
            float loud=0;
            foreach(var l in e.Audio.layers) if(l?.source && l.source.isPlaying)loud=Mathf.Max(loud,l.source.volume);
            e.Loop.volume=Mathf.Clamp(e.LoopVolume*loud,0,2);
            e.Loop.pitch=e.Pitch*Mathf.Lerp(.85f,1.3f,Mathf.Clamp01(e.Level));
        }
        static void Remove(Engine e)
        {
            Engines.Remove(e.Reader);
            if(e.Audio)
            {
                ByAudio.Remove(e.Audio);
                var layers=e.Audio.layers;
                for(int i=0;i<layers.Length && i<e.BasePitch.Length;i++) if(layers[i]!=null)layers[i].startPitch=e.BasePitch[i];
            }
            if(e.Loop)Object.Destroy(e.Loop);
        }

        [HarmonyPatch(typeof(LayeredAudioPortReader),"Init")]
        internal static class Attach
        {
            static void Postfix(LayeredAudioPortReader __instance)
            {
                try
                {
                    var audio=ReaderAudio(__instance)??__instance.GetComponent<LayeredAudio>();
                    if(!audio || audio.layers==null || ByAudio.TryGetValue(audio,out _))return;
                    var ta=__instance.GetComponentInParent<TrainAudio>();
                    var car=ta?AudioCar(ta):null;
                    if(!car)car=__instance.GetComponentInParent<TrainCar>();
                    if(!car)return;
                    if(Engines.TryGetValue(__instance,out var old))Remove(old);
                    var e=new Engine{Reader=__instance,Audio=audio,Car=car,BasePitch=audio.layers.Select(l=>l?.startPitch??1).ToArray()};
                    Engines[__instance]=e; ByAudio.Add(audio,e);
                    var (f,part)=Current(car);
                    Apply(e,f,part);
                }
                catch(Exception ex){ Main.WarnOnce("Engine sound: "+ex.Message); }
            }
        }
        [HarmonyPatch(typeof(LayeredAudioPortReader),"Deinit")]
        internal static class Detach
        {
            static void Prefix(LayeredAudioPortReader __instance)
            { if(Engines.TryGetValue(__instance,out var e))Remove(e); }
        }
        [ThreadStatic] static float scale;
        [ThreadStatic] static bool scaling;
        // Engine volume is scaled through each layer's master volume, so the game's own smoothing stays intact.
        [HarmonyPatch]
        internal static class VolumeHook
        {
            static IEnumerable<System.Reflection.MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(LayeredAudio),"Set",new[]{typeof(float)});
                yield return AccessTools.Method(typeof(LayeredAudio),"SetVolume",new[]{typeof(float)});
            }
            static void Prefix(LayeredAudio __instance,float __0,out (bool,float) __state)
            {
                __state=(scaling,scale);
                scaling=ByAudio.TryGetValue(__instance,out var e);
                if(scaling){ scale=e.Volume; e.Level=Mathf.Abs(__0); }
            }
            static void Postfix(LayeredAudio __instance)
            { if(ByAudio.TryGetValue(__instance,out var e))Follow(e); }
            static void Finalizer((bool,float) __state){ (scaling,scale)=__state; }
        }
        [HarmonyPatch(typeof(LayeredAudio.Layer),"SetVolume")]
        internal static class LayerLevel
        {
            static void Prefix(ref float __1){ if(scaling && scale!=1)__1*=scale; }
        }

        [HarmonyPatch(typeof(CarsSaveManager),"GetCarSaveData")]
        internal static class SaveShares
        {
            static void Postfix(TrainCar car,JObject __result)
            {
                try
                {
                    if(__result==null || !car || !Native.TryGetValue(car,out var map) || map.Count==0)return;
                    var json=new JObject();
                    foreach(var kv in map)json[kv.Key]=new JObject{["id"]=kv.Value.Id,["part"]=kv.Value.Part};
                    if(!(__result["carState"] is JObject nested))__result["carState"]=nested=new JObject();
                    nested[SaveKey]=json;
                }
                catch(Exception e){ Main.WarnOnce(e.ToString()); }
            }
        }
        [HarmonyPatch(typeof(CarsSaveManager),"RestoreCarState")]
        internal static class LoadShares
        {
            static void Postfix(TrainCar spawnedCar,JObject carState)
            {
                try
                {
                    if(!spawnedCar || !(carState?[SaveKey] is JObject json))return;
                    var map=Native.GetValue(spawnedCar,_=>new Dictionary<string,Share>());
                    foreach(var p in json.Properties())
                        if(p.Value is JObject o && o["id"]?.Type==JTokenType.String && Api.GetFuel((string)o["id"])!=null)
                        {
                            float part=o["part"]?.Type==JTokenType.Float||o["part"]?.Type==JTokenType.Integer?(float)o["part"]:0;
                            if(part>=.02f && part<=1)map[p.Name]=new Share{Id=(string)o["id"],Part=part};
                        }
                    Dirty=true;
                }
                catch(Exception e){ Main.WarnOnce(e.ToString()); }
            }
        }
    }
}
