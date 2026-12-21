using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    // Optional sounds for one fuel. Each clip is the ID of a sound registered with Api.RegisterSound,
    // or the path of an .ogg or .wav file inside the definition pack's asset folder.
    public sealed class FuelSounds
    {
        public string Fill;    // Loops at the terminal while this grade flows in. Replaces the native flow sound.
        public string Drain;   // Loops while this grade is drained at a terminal or with the comms radio.
        public float Volume=1;
        internal void Check()
        {
            foreach(var clip in new[]{Fill,Drain})
                if(clip!=null && (string.IsNullOrWhiteSpace(clip) || clip.Length>200))throw new ArgumentException("Sound references must be short, non-empty strings");
            if(!(Volume>=0 && Volume<=2))throw new ArgumentException("Sound Volume must be between 0 and 2");
        }
    }

    public static partial class Api
    {
        internal static readonly Dictionary<string,AudioClip> Sounds=new Dictionary<string,AudioClip>(StringComparer.Ordinal);
        // Make a clip available to FuelSounds by ID, for mods that load their own audio.
        public static void RegisterSound(string id,AudioClip clip)
        {
            Rules.Id(id);
            if(!clip)throw new ArgumentNullException(nameof(clip));
            Sounds[id]=clip;
            Main.Sounds();
        }
    }

    internal static class FuelAudio
    {
        static readonly Dictionary<string,AudioClip> Files=new Dictionary<string,AudioClip>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string,UnityWebRequest> Loading=new Dictionary<string,UnityWebRequest>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Failed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Start loading a fuel's sound files early so they are ready by the first fill.
        internal static void Prefetch(FuelType f)
        {
            if(f==null)return;
            Clip(f,f.Sounds?.Fill);
            Clip(f,f.Sounds?.Drain);
            Clip(f,f.EngineSound?.Loop);
        }
        // Returns null until a file has finished loading. Callers ask again on later frames.
        internal static AudioClip Clip(FuelType f,string reference)
        {
            if(f==null || string.IsNullOrEmpty(reference))return null;
            if(Api.Sounds.TryGetValue(reference,out var registered) && registered)return registered;
            if(f.Folder==null)return null;
            string path;
            try { path=Rules.AssetPath(f.Folder,reference); } catch(Exception e){ Main.WarnOnce("Sound "+reference+": "+e.Message); return null; }
            if(Files.TryGetValue(path,out var clip) && clip)return clip;
            if(Failed.Contains(path))return null;
            try
            {
                if(!Loading.TryGetValue(path,out var request))
                {
                    var ext=Path.GetExtension(path).ToLowerInvariant();
                    var type=ext==".ogg"?AudioType.OGGVORBIS:ext==".wav"?AudioType.WAV:AudioType.UNKNOWN;
                    if(type==AudioType.UNKNOWN || !File.Exists(path)){ Failed.Add(path); Main.WarnOnce("Sound file missing or not .ogg/.wav: "+path); return null; }
                    request=UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri,type);
                    ((DownloadHandlerAudioClip)request.downloadHandler).streamAudio=false;
                    request.SendWebRequest();
                    Loading[path]=request;
                }
                if(!request.isDone)return null;
                Loading.Remove(path);
                using(request)
                {
                    if(request.isNetworkError || request.isHttpError){ Failed.Add(path); Main.WarnOnce("Cannot load sound "+path+": "+request.error); return null; }
                    clip=DownloadHandlerAudioClip.GetContent(request);
                }
                if(!clip){ Failed.Add(path); return null; }
                clip.name=Path.GetFileNameWithoutExtension(path);
                Files[path]=clip;
                return clip;
            }
            catch(Exception e){ Failed.Add(path); Loading.Remove(path); Main.WarnOnce("Cannot load sound "+path+": "+e.Message); return null; }
        }

        internal static GameObject Loop(AudioClip clip,float volume,Transform parent,Vector3 local,UnityEngine.Audio.AudioMixerGroup mixer)
        {
            if(!clip || !parent)return null;
            var go=new GameObject("BetterFuelsApi.FuelSound");
            go.transform.SetParent(parent,false);
            go.transform.localPosition=local;
            var src=go.AddComponent<AudioSource>();
            src.clip=clip; src.loop=true; src.playOnAwake=false; src.dopplerLevel=0;
            src.spatialBlend=1; src.rolloffMode=AudioRolloffMode.Logarithmic; src.minDistance=1.5f; src.maxDistance=40;
            src.volume=Mathf.Clamp(volume,0,2);
            if(mixer)src.outputAudioMixerGroup=mixer;
            src.time=UnityEngine.Random.value*clip.length*.9f;
            src.Play();
            return go;
        }

        // The grade selected at a terminal, shared or custom.
        static FuelType Current(LocoResourceModule m)
        {
            var t=Api.GetSharedTerminal(m);
            if(t!=null)return Api.GetFuel(t.SelectedId);
            return Binding.Modules.TryGetValue(m,out var b)?b.fuel:null;
        }
        sealed class Playing { internal GameObject Go; internal string Key; }
        static readonly ConditionalWeakTable<LocoResourceModule,Playing> Active=new ConditionalWeakTable<LocoResourceModule,Playing>();
        static readonly AccessTools.FieldRef<LocoResourceModule,int> Flow=AccessTools.FieldRefAccess<LocoResourceModule,int>("flowMultiplier");
        static readonly AccessTools.FieldRef<LocoResourceModule,LayeredAudio[]> Native=AccessTools.FieldRefAccess<LocoResourceModule,LayeredAudio[]>("audioSourcesPerFlow");

        [HarmonyPatch(typeof(LocoResourceModule),"Update")]
        internal static class Terminal
        {
            static void Postfix(LocoResourceModule __instance)
            {
                try
                {
                    var m=__instance;
                    int flow=Flow(m);
                    bool draining=flow<0 && (m.IsFlowing || Draining.Get(m)!=null);
                    bool filling=flow>0 && m.IsFlowing;
                    var f=filling||draining?Current(m):null;
                    var reference=f?.Sounds==null?null:filling?f.Sounds.Fill:f.Sounds.Drain;
                    var clip=Clip(f,reference);
                    var key=clip?f.Id+"|"+reference:null;
                    Active.TryGetValue(m,out var p);
                    if(p?.Key!=key)
                    {
                        if(p!=null){ if(p.Go)Object.Destroy(p.Go); Active.Remove(m); p=null; }
                        if(key!=null)
                        {
                            var at=m.receiverRaycastOrigin?m.receiverRaycastOrigin:m.resourceHose?m.resourceHose.transform:m.transform;
                            p=new Playing{Key=key,Go=Loop(clip,f.Sounds.Volume,at,Vector3.zero,m.flowAudioLayered?m.flowAudioLayered.audioMixerGroup:null)};
                            Active.Add(m,p);
                        }
                    }
                    // A custom flow sound replaces the native one while it plays.
                    if(p!=null && Native(m) is LayeredAudio[] native)
                        foreach(var la in native) if(la)la.Set(0);
                }
                catch(Exception e){ Main.WarnOnce("Fuel sound: "+e.Message); }
            }
        }
    }
}
