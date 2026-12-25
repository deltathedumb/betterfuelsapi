using System;
using System.Collections.Generic;
using System.Linq;
using DV.Utils;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ServiceAPI
{
    // A stop the player built, and what was paid for it, for refunds.
    internal sealed class PlayerStop
    {
        public StopDef Stop;
        public int Base;
        // One of the game's stops, or a mod's, that the player changed. It is put back instead of scrapped.
        public bool Original;
        [JsonIgnore] internal bool Untouched;   // Opened to edit, but nothing changed yet. Not saved.
        public Dictionary<string,int> Paid=new Dictionary<string,int>();
    }
    // Keeps the stops that should exist standing, and the player's own in the save.
    internal static class World
    {
        internal static readonly Dictionary<string,LiveStop> Live=new Dictionary<string,LiveStop>(StringComparer.Ordinal);
        internal static readonly Dictionary<string,PlayerStop> Player=new Dictionary<string,PlayerStop>(StringComparer.Ordinal);
        static readonly Dictionary<string,string> failed=new Dictionary<string,string>(StringComparer.Ordinal);
        const string SaveKey="net.pixelateddream.ServiceTerminalApi.stops1";
        static SaveGameData session;
        static float next;

        static readonly AccessTools.FieldRef<SaveGameManager> manager=
            AccessTools.StaticFieldRefAccess<SaveGameManager>(AccessTools.Field(typeof(SingletonBehaviour<SaveGameManager>),"_instance"));
        internal static bool Ready=>PlayerManager.PlayerTransform && AStartGameData.carsAndJobsLoadingFinished && Templates.Ready && WorldMover.OriginShiftParent && Tracks.All.Length>0;

        internal static string Status(string id)
        {
            if(id!=null && Live.TryGetValue(id,out var s) && s.Root)return "Built";
            if(id!=null && failed.TryGetValue(id,out var why))return why;
            return Api.StopDefs.Any(x=>x.Id==id) || (id!=null && Player.ContainsKey(id))?"Waiting for a save":"Unregistered";
        }
        internal static void Tick()
        {
            if(Time.realtimeSinceStartup<next)return;
            next=Time.realtimeSinceStartup+1;
            foreach(var gone in Live.Where(x=>!x.Value.Root).Select(x=>x.Key).ToList())Live.Remove(gone);
            if(!Ready)return;
            Load();
            // The player's version of a mod's stop has the same ID and comes first.
            foreach(var d in Player.Values.Select(p=>p.Stop).Concat(Api.StopDefs.Where(s=>!Player.ContainsKey(s.Id))).ToList())
                if(!Live.ContainsKey(d.Id) && !failed.ContainsKey(d.Id))Place(d);
        }
        // Build a stop now, in place of an earlier version of it. False when it could not be built.
        internal static bool Place(StopDef d)=>Place(d,out _);
        internal static bool Place(StopDef d,out string why)
        {
            Take(d.Id);
            why=null;
            try
            {
                Existing.Park(d);
                var live=Builder.Build(d);
                Live[d.Id]=live; failed.Remove(d.Id);
                Api.RaiseBuilt(live);
                Main.Log("Built "+d.Id+" on "+live.Spot.Track.name+" at "+live.Spot.Distance.ToString("0.0")+" m: "+string.Join(", ",d.AllTerminals));
                return true;
            }
            catch(Exception e)
            {
                Existing.Unpark(d.Id);
                failed[d.Id]=why=e.Message;
                Main.Warn("Stop "+d.Id+" could not be built: "+e);
                return false;
            }
        }
        internal static void Remove(string id){ Take(id); Existing.Unpark(id); }
        // Put back what a changed stop was before: the game's own, or the mod's.
        internal static void Restore(PlayerStop p)
        {
            var id=p.Stop.Id;
            Player.Remove(id); Remove(id);
            if(!p.Untouched)Main.Log("Put back "+id+" ("+p.Stop.Name+") as it was.");
            var mod=Api.StopDefs.FirstOrDefault(s=>s.Id==id);
            if(mod!=null)Place(mod);
        }
        static void Take(string id)
        {
            failed.Remove(id);
            if(!Live.TryGetValue(id,out var live))return;
            Live.Remove(id);
            if(live.Root)Api.RaiseRemoved(live);
            Builder.Demolish(live);
        }

        // ---- The player's stops ----
        static void Load()
        {
            var m=manager(); var data=m?m.data:null;
            if(ReferenceEquals(data,session))return;
            session=data;
            foreach(var id in Player.Keys.ToList())Remove(id);
            Player.Clear(); failed.Clear(); kept.Clear();
            if(data==null)return;
            if(!(data.GetJObject(SaveKey)?["stops"] is JArray list)){ Main.Log("This save has no stops of its own."); return; }
            foreach(var item in list)
                try
                {
                    var p=item.ToObject<PlayerStop>();
                    p.Stop.Check(); p.Stop.Complete(Api.GetTerminal,Api.GetTerminalSet); p.Stop.PlayerBuilt=true;
                    if(p.Paid==null)p.Paid=new Dictionary<string,int>();
                    Player.Add(p.Stop.Id,p);
                }
                catch(Exception e){ Main.Warn("A stop in this save was skipped: "+e.Message); kept.Add(item); }
            Main.Log("Stops in this save: "+(Player.Count==0?"none":string.Join(", ",Player.Values.Select(p=>p.Stop.Id+" ("+p.Stop.Name+")")))+(kept.Count>0?", and "+kept.Count+" that could not be read":""));
        }
        // Stops that could not be read, for example because a mod with their terminals is missing. They stay in the save.
        static readonly List<JToken> kept=new List<JToken>();
        static JObject Json()
        {
            var list=new JArray(Player.Values.Where(p=>!p.Untouched).Select(p=>JToken.FromObject(p,JsonSerializer.Create(new JsonSerializerSettings{NullValueHandling=NullValueHandling.Ignore}))));
            foreach(var k in kept)list.Add(k);
            return new JObject{["stops"]=list};
        }
        internal static void Save()=>session?.SetJObject(SaveKey,Json());
        internal static string NewId()
        {
            for(int i=1;;i++){ var id="player."+i; if(!Player.ContainsKey(id) && !Live.ContainsKey(id))return id; }
        }
        [HarmonyPatch(typeof(SaveGameManager),"DoSaveIO")]
        internal static class Write
        {
            static void Prefix(SaveGameData __0)
            { try { if(__0!=null && ReferenceEquals(__0,session))Save(); } catch(Exception e){ Main.Warn("Saving stops: "+e.Message); } }
        }
    }
}
