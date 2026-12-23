using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using LocoSim.Resources;
using Newtonsoft.Json;
using UnityEngine;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    // How a fuel gets from a terminal into a vehicle.
    // Terminal: whatever the terminal already has. Hose: plugged into a socket on the vehicle.
    // Spout: a coal or water tower lined up over a receiver on the vehicle. LeverOnly: no connection.
    public enum FuelFeed { Terminal, Hose, Spout, LeverOnly }

    // A vehicle's own answer, which wins over the fuel's and its group's FuelFeedSetup. In a CCL car mod's
    // BetterFuels.json this is an entry in Feeds. Name one Fuel, or a Group (dv.diesel and the other native ones
    // included) for everything in it. Code can set FuelFeedSetup instead of Feed to decide per car.
    public sealed class FeedSpec
    {
        public string Fuel, Group;
        public string[] Liveries=Array.Empty<string>();
        public FuelFeed? Feed;
        [JsonIgnore] public Func<TrainCar,FuelFeed> FuelFeedSetup;
        internal string Key=>Fuel??Group;
        internal FuelFeed For(TrainCar car)=>FuelFeedSetup!=null?FuelFeedSetup(car):Feed.Value;
        internal void Check()
        {
            if((Fuel==null)==(Group==null))throw new ArgumentException("A feed names either a Fuel or a Group");
            Rules.Id(Key);
            if(Feed.HasValue==(FuelFeedSetup!=null))throw new ArgumentException("A feed for "+Key+" needs Feed or FuelFeedSetup");
            Feeds.Valid(Feed);
            if(Liveries==null || Liveries.Length==0 || Liveries.Any(string.IsNullOrWhiteSpace))throw new ArgumentException("A feed for "+Key+" needs Liveries");
        }
    }

    public static partial class Api
    {
        internal static readonly Dictionary<string,Dictionary<string,FeedSpec>> CarFeeds=new Dictionary<string,Dictionary<string,FeedSpec>>();
        internal static bool HasFeed(string livery,string key)=>CarFeeds.TryGetValue(livery,out var d) && d.ContainsKey(key);
        // Let a vehicle override how it takes a fuel, or every fuel of a group.
        public static void RegisterFeed(FeedSpec spec)
        {
            if(spec==null)throw new ArgumentNullException(nameof(spec));
            spec.Check();
            var liveries=spec.Liveries.Distinct().ToArray();
            foreach(var l in liveries)if(HasFeed(l,spec.Key))throw new ArgumentException("Duplicate feed "+l+" / "+spec.Key);
            Main.Sharing(); Main.Feeds();
            foreach(var l in liveries)
            {
                if(!CarFeeds.TryGetValue(l,out var d))CarFeeds.Add(l,d=new Dictionary<string,FeedSpec>());
                d.Add(spec.Key,spec);
            }
        }
        internal static FeedSpec CarFeed(string id,TrainCar car)
        {
            if(id==null || !car || !car.carLivery || !CarFeeds.TryGetValue(car.carLivery.id,out var d))return null;
            if(d.TryGetValue(id,out var spec))return spec;
            var group=GetFuel(id)?.Group;
            return group!=null && d.TryGetValue(group,out spec)?spec:null;
        }
        // The feed for a fuel ID, or a native group ID for its standard resource. The vehicle's own setting comes
        // first, then the fuel's FuelFeedSetup, which asks its group. A null car means "in general".
        public static FuelFeed GetFuelFeed(string id,TrainCar car)
        {
            try
            {
                var own=CarFeed(id,car);
                if(own!=null)return own.For(car);
                var f=GetFuel(id);
                return f!=null?f.FuelFeedSetup(car):GetGroup(id)?.FuelFeedSetup(null,car) ?? FuelFeed.Terminal;
            }
            catch(Exception e){ Main.WarnOnce("FuelFeedSetup for "+id+": "+e.Message); return FuelFeed.Terminal; }
        }
    }

    // The game treats a terminal with no hose and no spout as lever-only, and otherwise waits for whichever it has.
    // So the feed is applied by lending the terminal only the connection the selected fuel and vehicle need.
    internal static class Feeds
    {
        internal static void Valid(FuelFeed? feed)
        {
            if(feed.HasValue && !Enum.IsDefined(typeof(FuelFeed),feed.Value))throw new ArgumentException("Feed must be Terminal, Hose, Spout or LeverOnly");
        }
        // The feed a new group gets when neither it nor the fuel chooses one: a spout for solids, a hose for the rest.
        internal static FuelFeed Default(string unit)=>unit=="kg" || unit=="t"?FuelFeed.Spout:FuelFeed.Hose;

        sealed class State
        {
            // The terminal's own equipment, kept here while a feed hides it from the game.
            internal PluggableObject Hose;
            internal Transform Ray;
            internal bool Both, Stop, Cabinet;
            internal string Refusal;
            internal float Next, FillerAt;
            internal TrainCar FillerCar;
            internal FuelFeed FillerFeed;
            internal bool Filler,Found;
            internal LayeredAudio[] Sounds;
        }
        static readonly ConditionalWeakTable<LocoResourceModule,State> States=new ConditionalWeakTable<LocoResourceModule,State>();
        static readonly AccessTools.FieldRef<LocoResourceModule,PitStopStation> StationOf=
            AccessTools.FieldRefAccess<LocoResourceModule,PitStopStation>("pitStopStation");

        internal static string HoseId(FuelGroup.FuelType f)=>f.Hose??f.GroupInfo?.Hose;
        const string Cable="electric-charge-cable";
        // An added cabinet at this service point whose hose has this ID, or null.
        internal static LocoResourceModule HoseAt(PitStopStation station,bool electric,string id)
        {
            if(id==null)return null;
            var all=station && station.locoResourceModules?station.locoResourceModules.resourceModules:null;
            return all?.FirstOrDefault(m=>
            {
                if(!m)return false;
                var hose=Hose(m);
                if(!hose || (hose.connectionTag==Cable)!=electric)return false;
                var added=m.GetComponentInParent<GroupCabinet>();
                return (added?added.Hose:null)==id;
            });
        }
        internal static PluggableObject Hose(LocoResourceModule m)=>States.TryGetValue(m,out var s)?s.Hose:m.resourceHose;
        internal static bool HasSpout(LocoResourceModule m)=>(States.TryGetValue(m,out var s)?s.Ray:m.receiverRaycastOrigin) && m.receiverRaycastLength>0;
        // The terminal has been given a hose of its own, or lost it.
        internal static void TakeOwn(LocoResourceModule m)
        {
            if(!States.TryGetValue(m,out var s))return;   // Seen for the first time on its next update.
            s.Hose=m.resourceHose; s.FillerCar=null; s.Next=0;
        }
        // Give the terminal its own equipment back, before it is copied. The feed is applied again on its next update.
        internal static void Reset(LocoResourceModule m)
        {
            if(!States.TryGetValue(m,out var s))return;
            Lend(m,s,true,true); s.Refusal=null; s.Next=0;
        }
        static void Lend(LocoResourceModule m,State s,bool hose,bool spout,PluggableObject other=null)
        {
            m.resourceHose=!hose?null:other?other:s.Hose;
            m.receiverRaycastOrigin=spout?s.Ray:null;
            m.bothChecksRequired=s.Both && hose && spout;
            // The game plays a different flow sound for lever, hose and spout, and gives each terminal only its usual one.
            var now=SoundsOf(m);
            if(now==null || s.Sounds==null)return;
            var want=Route(s.Sounds,hose==spout?(hose?-1:0):hose?1:2,x=>x);
            for(int i=0;i<now.Length;i++)
                if(!ReferenceEquals(now[i],want[i])){ if(now[i])now[i].Set(0); now[i]=want[i]; }
        }
        static readonly AccessTools.FieldRef<LocoResourceModule,LayeredAudio[]> SoundsOf=
            AccessTools.FieldRefAccess<LocoResourceModule,LayeredAudio[]>("audioSourcesPerFlow");
        // Flow sounds by mode (lever, hose, spout). When the mode in use has none, it borrows the terminal's own.
        internal static T[] Route<T>(T[] own,int mode,Func<T,bool> has) where T:class
        {
            if(mode<0 || mode>=own.Length || has(own[mode]))return own;
            var moved=new T[own.Length];
            moved[mode]=own.FirstOrDefault(has);
            return moved;
        }

        static void Refresh(LocoResourceModule m,State s)
        {
            s.Refusal=null;
            var station=StationOf(m);
            var pit=station?station.pitstop:null;
            var car=pit && pit.IsOccupied?pit.SelectedCar:null;
            var feed=FuelFeed.Terminal;
            string id=null;
            if(car)
            {
                id=Api.GetSharedTerminal(m)?.SelectedId ?? (Binding.Modules.TryGetValue(m,out var b)?b.SelectedId:Rules.Stock.First(x=>x.Value==m.resourceType).Key);
                // A custom stop's Equipment already says how it connects. Only the vehicle can override that.
                feed=s.Stop && Api.CarFeed(id,car)==null?FuelFeed.Terminal:Api.GetFuelFeed(id,car);
            }
            // An outlet on a terminal that the game fills with the lever alone, such as oil. It is used while the feed says so,
            // by vehicles that have a socket for it. The rest, such as steam locomotives, keep to the lever.
            bool extra=s.Hose && !s.Cabinet && !s.Stop && m.resourceType!=DV.ThingTypes.ResourceType.Fuel && m.resourceType!=DV.ThingTypes.ResourceType.ElectricCharge;
            if(feed==FuelFeed.LeverOnly || (extra && feed==FuelFeed.Terminal)){ Lend(m,s,false,false); return; }
            if(feed==FuelFeed.Terminal){ Lend(m,s,true,true); return; }
            bool hose=feed==FuelFeed.Hose;
            var plug=s.Hose;
            if(hose?!plug:!s.Ray)
            {
                Lend(m,s,true,true);
                if(m.AbsoluteMaxValue<=0)return;
                if(s.Cabinet)s.Refusal=hose?"NO HOSE HERE":"NO SPOUT HERE";
                else if(hose)return;   // No hose of its own (yet), so the lever alone, as the game has it.
                Main.WarnOnce(id+" needs a "+(hose?"hose":"spout")+", but the "+m.name+" terminal at "+Locations.Yard(m.transform.position)+" has none."+(s.Cabinet?"":" It works as usual."));
                return;
            }
            bool filler=Filler(m,s,car,feed,plug);
            if(hose && extra && !s.Found){ Lend(m,s,false,false); return; }
            Lend(m,s,hose,!hose,plug);
            if(m.AbsoluteMaxValue<=0 || filler)return;
            s.Refusal="NO FILLER";
            Main.WarnOnce((car.carLivery?car.carLivery.id:car.name)+" has nowhere to connect a "+(hose?"hose":"spout")+" for "+id+
                ". Give it a "+(hose?"fuel cap (a PlugSocket for "+plug.connectionTag+")":"LocoResourceReceiver for "+m.resourceType)+
                ", override FuelFeedSetup, or add the car to Feeds in BetterFuels.json.");
        }
        // Whether the vehicle has the matching socket or receiver. Hatches load only while the player is near.
        static bool Filler(LocoResourceModule m,State s,TrainCar car,FuelFeed feed,PluggableObject plug)
        {
            if(ReferenceEquals(s.FillerCar,car) && s.FillerFeed==feed && Time.time<s.FillerAt+2)return s.Filler;
            s.FillerCar=car; s.FillerFeed=feed; s.FillerAt=Time.time;
            bool found=feed==FuelFeed.Hose
                ?Parts<PlugSocket>(car).Any(x=>x.connectionTag==plug.connectionTag && (string.IsNullOrEmpty(m.hoseSocketTag) || x.socketTag==m.hoseSocketTag))
                :Parts<LocoResourceReceiver>(car).Any(x=>x.resourceType==m.resourceType);
            s.Found=found;
            return s.Filler=found || !car.AreExternalInteractablesLoaded;
        }
        static IEnumerable<T> Parts<T>(TrainCar car) where T:Component
        {
            var parts=car.GetComponentsInChildren<T>(true).AsEnumerable();
            var hatches=car.loadedExternalInteractables;
            return hatches && !hatches.transform.IsChildOf(car.transform)?parts.Concat(hatches.GetComponentsInChildren<T>(true)):parts;
        }

        static bool Refused(LocoResourceModule m,out string text)
        {
            text=States.TryGetValue(m,out var s)?s.Refusal:null;
            return text!=null;
        }

        [HarmonyPatch(typeof(LocoResourceModule),"Update")]
        internal static class Connection
        {
            static void Prefix(LocoResourceModule __instance)
            {
                if(!States.TryGetValue(__instance,out var s))
                {
                    if(!Rules.Stock.ContainsValue(__instance.resourceType))return;   // Repairs have nothing to connect.
                    var station=StationOf(__instance);
                    s=new State{Hose=__instance.resourceHose,Ray=__instance.receiverRaycastOrigin,Both=__instance.bothChecksRequired,Sounds=SoundsOf(__instance)?.ToArray(),
                        Stop=station && Binding.Stations.TryGetValue(station,out _),Cabinet=__instance.GetComponentInParent<GroupCabinet>()};
                    States.Add(__instance,s);
                }
                if(Time.time<s.Next && s.Next<=Time.time+1)return;
                s.Next=Time.time+.2f;
                try { Refresh(__instance,s); }
                catch(Exception e){ Lend(__instance,s,true,true); Main.WarnOnce("Fuel feed: "+e.Message); }
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"IsReady",MethodType.Getter)]
        internal static class Ready
        {
            static void Postfix(LocoResourceModule __instance,ref bool __result)
            { if(__result && Refused(__instance,out _))__result=false; }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateStatusText")]
        internal static class Status
        {
            [HarmonyPriority(Priority.High)]
            static void Postfix(LocoResourceModule __instance)
            {
                if(!Refused(__instance,out var text) || !__instance.IsTrainPresent)return;
                __instance.statusText.color=__instance.colHardError;
                __instance.statusText.text=text;
            }
        }
    }
}
