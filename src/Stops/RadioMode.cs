using System;
using System.Collections.Generic;
using System.Linq;
using DV;
using DV.Utils;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // SERVICE STOPS on the comms radio.
    //   Aim at a track and press: a new stop, just a car selector and a register.
    //   Aim at a stop you built and press: a menu to add, move, reorder or scrap its parts.
    // Every list works the same way: the arrows or scroll wheel step through it, and pressing picks.
    internal sealed class RadioMode : MonoBehaviour, ICommsRadioMode
    {
        const string Title="SERVICE STOPS";
        const float Range=100;
        static readonly Color Laser=new Color(.2f,1f,.5f,1f);
        static StopSettings Settings=>ServiceAPI.Main.Settings;

        enum Step { Off, Aim, List, Carry, Nudge, Trigger, Order }
        sealed class Entry { internal string Text,Action="SELECT"; internal Action Do; internal Transform Show; }
        // A part being carried or transformed. The first one leads, and the others keep their place around it.
        sealed class Held
        {
            internal int Index; internal PartDef Def; internal Transform Object; internal List<Block> Shape;
            internal Vector3 From,Offset; internal Quaternion FromTurn; internal float OffsetTurn;
            internal bool Follows;   // A pump that goes along with its group, and still lines up by itself.
        }

        static readonly AccessTools.FieldRef<CommsRadioController,List<ICommsRadioMode>> Modes=AccessTools.FieldRefAccess<CommsRadioController,List<ICommsRadioMode>>("allModes");
        static readonly AccessTools.FieldRef<CommsRadioController,HashSet<int>> Disabled=AccessTools.FieldRefAccess<CommsRadioController,HashSet<int>>("disabledModeIndices");
        static readonly List<RadioMode> all=new List<RadioMode>();

        CommsRadioController radio;
        CommsRadioCarDeleter donor;
        CommsRadioCarSpawner builder;
        Transform origin;
        Step step;
        string shown,message;
        float messageUntil;

        // What is being worked on.
        PlayerStop stop;
        PartDef group;          // Where the next single terminal goes. Null starts a new group.
        List<Entry> list=new List<Entry>(); int index; string heading;
        readonly List<int> picked=new List<int>(); bool picking; Transform aimed;
        readonly List<Held> held=new List<Held>(); readonly List<Collider> switchedOff=new List<Collider>();
        Vector3 leadAt,checkedAt; float turn,checkedTurn=float.NaN,checkNext; string problem; bool grounded;
        int axis,size=2;
        string ordering;
        Spot spot; string target; PitStopStation gameStop;   // What the laser is on: a track, a built stop or one of the game's.
        List<RailTrack> near=new List<RailTrack>(); Vector3 nearAt; float nearNext;
        List<PitStop> pits=new List<PitStop>();
        readonly Dictionary<Transform,Bounds> boxes=new Dictionary<Transform,Bounds>();

        [HarmonyPatch(typeof(CommsRadioController),"Awake")]
        internal static class Inject
        {
            static void Postfix(CommsRadioController __instance)
            {
                try
                {
                    var modes=Modes(__instance);
                    if(modes==null || !__instance.gameObject.scene.IsValid())return;
                    var mode=__instance.gameObject.AddComponent<RadioMode>();
                    mode.radio=__instance; mode.donor=__instance.deleteControl; mode.builder=__instance.carSpawnerControl; mode.origin=mode.donor.signalOrigin;
                    modes.Add(mode); all.Add(mode);
                    Availability();
                }
                catch(Exception e){ ServiceAPI.Main.WarnOnce("Comms radio: "+e.Message); }
            }
        }
        // The mode is only on the dial while it is switched on and the difficulty allows it.
        internal static void Availability()
        {
            all.RemoveAll(m=>!m);
            foreach(var m in all)
            {
                int i=Modes(m.radio)?.IndexOf(m)??-1;
                if(i<0)continue;
                if(Economy.Allowed && !TutorialHelper.InRestrictedMode)Disabled(m.radio).Remove(i); else Disabled(m.radio).Add(i);
            }
        }

        public ButtonBehaviourType ButtonBehaviour=>step==Step.Off?ButtonBehaviourType.Regular:ButtonBehaviourType.Override;
        public void OverrideSignalOrigin(Transform t){ origin=t; }
        public Color GetLaserBeamColor()=>Laser;
        public void SetStartingDisplay(){ shown=null; Show("Build and edit your own service stops","START"); }
        public void Enable(){ shown=null; if(step==Step.Off)SetStartingDisplay(); }
        public void Disable(){ PutBack(); Reset(); }
        void Reset()
        {
            // Opened, but nothing changed: the original comes back as it was.
            if(stop!=null && stop.Untouched && World.Player.TryGetValue(stop.Stop.Id,out var p) && p==stop)World.Restore(stop);
            Clear();
        }
        void Clear(){ step=Step.Off; stop=null; group=null; picked.Clear(); held.Clear(); switchedOff.Clear(); list=new List<Entry>(); boxes.Clear(); Hide(); shown=null; message=null; }
        void OnDestroy(){ foreach(var h in highlights)if(h)Destroy(h); }

        // ---- Buttons ----
        public void OnUse()=>Safely(Use);
        public void OnUpdate()=>Safely(Tick);
        void Safely(Action go)
        {
            try { go(); }
            catch(Exception e){ ServiceAPI.Main.WarnOnce("Comms radio: "+e); PutBack(); Reset(); SetStartingDisplay(); }
        }
        void Use()
        {
            if(!World.Ready){ Say("The world is still loading",true); return; }
            switch(step)
            {
                case Step.Off: Go(Step.Aim); Sound(donor.confirmSound); break;
                case Step.Aim: UseAim(); break;
                case Step.List: if(list.Count>0)list[Mathf.Clamp(index,0,list.Count-1)].Do?.Invoke(); break;
                case Step.Carry: if(grounded)Drop(); else { PutBack(); Sound(donor.cancelSound); ShowMove(); } break;
                case Step.Nudge: Sound(donor.confirmSound); ShowTransform(axis); break;
                case Step.Trigger: UseTrigger(); break;
                case Step.Order: ordering=null; Sound(donor.confirmSound); ShowMenu(); break;
            }
        }
        public bool ButtonACustomAction()=>Turn(-1);
        public bool ButtonBCustomAction()=>Turn(1);
        bool Turn(int by)
        {
            switch(step)
            {
                case Step.List: if(list.Count<2)return false; index=((index+by)%list.Count+list.Count)%list.Count; message=null; return true;
                case Step.Carry: turn=Place.Norm(turn+15*by); return true;
                case Step.Nudge: Safely(()=>Nudge(by)); return true;
                case Step.Order: bool moved=false; Safely(()=>moved=Shift(by)); return moved;
                default: return false;
            }
        }
        void Tick()
        {
            if(step==Step.Off || !World.Ready)return;
            if(!Economy.Allowed){ PutBack(); Reset(); SetStartingDisplay(); return; }
            if(stop!=null && (!World.Player.ContainsKey(stop.Stop.Id) || Live==null)){ Reset(); Go(Step.Aim); }
            Nearby();
            switch(step)
            {
                case Step.Aim: Aim(); break;
                case Step.List: Draw(); break;
                case Step.Carry: Carry(); break;
                case Step.Nudge: ShowNudge(); break;
                case Step.Trigger: AimTrigger(); break;
                case Step.Order: Mark(Module(ordering)); Show(Api.GetTerminal(ordering).Name+"\nMove it left or right","DONE"); break;
            }
        }
        LiveStop Live=>stop!=null && Api.GetLiveStop(stop.Stop.Id) is LiveStop s && s.Root?s:null;
        void Go(Step s){ step=s; message=null; shown=null; picking=false; Hide(); }

        // ---- Aiming at the world ----
        void Aim()
        {
            var hit=StopUnderLaser(out var part);
            gameStop=null;
            if(hit!=null && (hit.Def.PlayerBuilt || Settings.EditExisting))
            {
                target=hit.Def.Id; spot=default; problem=null;
                Mark(part);
                Show((hit.Def.Name??hit.Def.Id)+"\n"+Count(hit.Def.AllTerminals.Count()),"EDIT");
                return;
            }
            target=null;
            if(Settings.EditExisting && (gameStop=GameStopUnderLaser())){ AimGameStop(); return; }
            spot=Under(out var point)?Tracks.Nearest(point,7,near):default;
            if(!spot.Valid){ Hide(); Show("Aim at a track to build a stop\nor at your stop to change it","EXIT"); return; }
            // Close to one of the player's own: that is the one meant.
            var own=World.Live.Values.FirstOrDefault(l=>l.Root && (l.Def.PlayerBuilt || Settings.EditExisting) && Vector3.Distance(l.Root.transform.position,spot.Position)<Settings.MinStopSpacing);
            if(own!=null){ target=own.Def.Id; MarkTrigger(own.Root.transform.position,own.Root.transform.rotation,true); Show(own.Def.Name??own.Def.Id,"EDIT"); return; }
            if(Settings.EditExisting)
            {
                var at=spot.Position; var pit=pits.Where(p=>p && p.isActiveAndEnabled && Flat(p.transform.position-at)<Settings.MinStopSpacing).OrderBy(p=>Flat(p.transform.position-at)).FirstOrDefault(p=>Existing.Of(p.transform));
                if(pit){ gameStop=Existing.Of(pit.transform); AimGameStop(); return; }
            }
            bool other=spot.Track!=lookedAt.Track || spot.Away<0!=lookedAt.Away<0 || Math.Abs(spot.Distance-lookedAt.Distance)>.05;
            if(Time.time>lookNext+(other?0:.4f)){ lookedAt=spot; lookNext=Time.time+.1f; refusal=Refuse(spot,null)??Encroaches(NewStop(spot),spot,null); }
            problem=refusal;
            int price=Economy.NewStop;
            if(problem==null && Economy.Money<price)problem="Not enough money";
            MarkTrigger(spot.Position,spot.Rotation,problem==null);
            MarkBox(1,Row(spot),Quaternion.LookRotation(spot.Away<0?spot.Right:-spot.Right,Vector3.up),new Vector3(1.3f,2.1f,.5f),problem==null);
            Show("New stop here\n"+Economy.Text(price)+(problem!=null?"\n"+problem:""),problem==null?"BUILD":"");
        }
        Spot lookedAt; float lookNext; string refusal;
        static Vector3 Row(Spot s)=>s.Position+s.Right*(s.Away<0?-Layout.Lateral:Layout.Lateral)+Vector3.up*1.05f;
        static string Count(int n)=>n==0?"No terminals yet":n==1?"1 terminal":n+" terminals";
        void AimGameStop()
        {
            spot=default; problem=null;
            var pit=gameStop.pitstop.transform;
            MarkTrigger(pit.position,pit.rotation,true);
            Show(Existing.NameOf(gameStop)+"\n"+Count(Existing.Modules(gameStop).Count),"EDIT");
        }
        // The game's own stop that the laser hits first, through vehicles.
        PitStopStation GameStopUnderLaser()
        {
            if(!origin)return null;
            foreach(var hit in Physics.RaycastAll(origin.position,origin.forward,Range,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance))
            {
                if(hit.collider.GetComponentInParent<TrainCar>() || hit.collider.transform.IsChildOf(PlayerManager.PlayerTransform) || hit.collider.transform.IsChildOf(radio.transform))continue;
                return Existing.Of(hit.collider.transform);
            }
            return null;
        }
        // Open a stop that isn't the player's. It turns into the player's with the first change.
        bool Adopt(Func<StopDef> read)
        {
            StopDef d=null; string why;
            try { d=read(); } catch(Exception e){ why=e.Message; ServiceAPI.Main.Log("Can't edit this stop: "+e); Say(why,true); return false; }
            var made=new PlayerStop{Stop=d,Original=true,Untouched=true};
            World.Player[d.Id]=made; boxes.Clear();
            if(World.Place(d,out why)){ stop=made; return true; }
            World.Restore(made); Say(why,true); return false;
        }
        void UseAim()
        {
            if(gameStop)
            {
                if(Existing.InUse(gameStop)){ Say("In use. Let go of levers and hoses first",true); return; }
                var s=gameStop;
                if(!Adopt(()=>Existing.Read(s,near)))return;
                group=stop.Stop.Parts.LastOrDefault(p=>p.Kind==PartDef.Group);
                Sound(donor.confirmSound); ShowMenu(); return;
            }
            if(target!=null && !World.Player.ContainsKey(target))
            {
                var live=Api.GetLiveStop(target);
                if(live==null)return;
                if(live.InUse){ Say("In use. Let go of levers and hoses first",true); return; }
                if(!Adopt(()=>{ var d=live.Def.Copy(); d.PlayerBuilt=true; if(d.Name==null)d.Name=d.Id.Length>30?d.Id.Substring(0,30):d.Id; return d; }))return;
                group=stop.Stop.Parts.LastOrDefault(p=>p.Kind==PartDef.Group);
                Sound(donor.confirmSound); ShowMenu(); return;
            }
            if(target!=null)
            {
                StopUnderLaser(out var part);
                stop=World.Player[target];
                var aimed=part?part.GetComponent<BuiltPart>()?.Def:null;
                group=aimed!=null && aimed.Kind==PartDef.Group?aimed:stop.Stop.Parts.LastOrDefault(p=>p.Kind==PartDef.Group);
                Sound(donor.confirmSound);
                ShowMenu();
                return;
            }
            if(!spot.Valid){ Reset(); SetStartingDisplay(); Sound(donor.cancelSound); return; }
            int price=Economy.NewStop;
            var d=NewStop(spot);
            problem=Refuse(spot,null)??Encroaches(d,spot,null);
            if(problem!=null && problem.EndsWith("way"))ServiceAPI.Main.Log("Refused on "+spot.Track.name+": "+problem.Replace("\n",": ")+" ("+blamed+")");
            if(problem!=null || !Economy.Pay(price)){ Say(problem??"Not enough money",true); return; }
            var made=new PlayerStop{Stop=d,Base=price};
            World.Player[d.Id]=made;
            if(!World.Place(d,out var why)){ World.Player.Remove(d.Id); World.Remove(d.Id); Economy.Give(price); Say(why,true); return; }
            World.Save(); Spent(price);
            stop=made; group=null;
            ShowAdd();
        }
        static StopDef NewStop(Spot spot)
        {
            var d=new StopDef{Id=World.NewId(),Track=spot.Track.name,Distance=spot.Distance,Side=spot.Away<0?"Left":"Right",Ground=GroundBeside(spot),PlayerBuilt=true};
            var at=spot.Absolute; d.Position=new[]{at.x,at.y,at.z};
            d.Name="MY STOP "+d.Id.Substring(d.Id.IndexOf('.')+1);
            d.Complete(Api.GetTerminal,Api.GetTerminalSet);
            return d;
        }
        // Why a stop can't have its trigger here, or null.
        string Refuse(Spot s,LiveStop moving)
        {
            foreach(var p in pits)
                if(p && p.isActiveAndEnabled && (moving==null || p!=moving.Station.pitstop) && Flat(p.transform.position-s.Position)<Settings.MinStopSpacing)return "Too close to another stop";
            if(Settings.StraightOnly)
            {
                if(s.Track.isJunctionTrack)return "Not on a switch";
                if(s.Track.GetComponentInParent<TurntableRailTrack>())return "Not on a turntable";
                if(s.Distance<Clearance.PlateHalf || s.Distance>Tracks.Length(s.Track)-Clearance.PlateHalf)return "Too close to the end of this track";
                if(Clearance.Bend(s)>Clearance.Straight)return "Only on straight track";
            }
            if(Settings.KeepClear)
            {
                // Rails of another track beside or under the plate.
                foreach(var along in new[]{-2.5f,0,2.5f})
                {
                    var at=s.Position+s.Forward*along; var other=Tracks.Nearest(at,2.6f,near.Where(t=>t!=s.Track),2);
                    if(other.Valid && Math.Abs(Vector3.Dot(other.Position-at,s.Right))>.3f && Math.Abs(Vector3.Dot(other.Position-at,s.Forward))<.5f)return "Too close to another track";
                }
                var hit=Clearance.InTheWay(new[]{new Block(new Vector3(0,.9f,0),new Vector3(1.5f,0,0),new Vector3(0,.6f,0),new Vector3(0,0,Clearance.PlateHalf)).In(s.Position,s.Rotation)},moving);
                if(hit)return Blame(hit);
            }
            return null;
        }
        string Blame(Collider hit)
        {
            blamed=hit.name;
            for(var t=hit.transform.parent;t && blamed.Length<80;t=t.parent)blamed=t.name+"/"+blamed;
            return "Something is in the way";
        }
        string blamed;   // For the log, when it is refused.

        // ---- Room for the parts ----
        // Why these boxes, in world space, can't be here, or null.
        string InTheWay(List<Block> blocks,List<(Vector3 A,Vector3 B)> track,bool tower,LiveStop own)
        {
            if(Clearance.OnTrack(blocks,track,tower))return "Too close to a track";
            var hit=Clearance.InTheWay(blocks,own);
            return hit?Blame(hit):null;
        }
        static bool IsPump(PartDef p)=>p.Kind==PartDef.Outlet && Api.GetTerminal(p.For).Outlet==Components.DieselOutlet;
        static bool IsTower(PartDef p)=>p.Kind==PartDef.Outlet && Api.GetTerminal(p.For).IsTower;
        // Why a stop can't be laid out like this, or null. Parts that already stand where they are to be are left alone.
        string Encroaches(StopDef d,Spot at,LiveStop now)
        {
            if(!Settings.KeepClear)return null;
            var track=Tracks.Around(at.Position,Settings.MaxPartDistance+25,near);
            List<Block> Lay(PartDef p,Place to)=>Clearance.Of(p).Select(b=>b.At(to).In(at.Position,at.Rotation)).ToList();
            var places=Builder.Arrange(d,(p,to)=>InTheWay(Lay(p,to),track,IsTower(p),now)!=null);
            // Towers, and pumps that stand apart, keep the free place that was found for them here, on the ground they stand on.
            bool apart=Builder.PumpsApart(d);
            foreach(var p in d.Parts.Where(p=>(IsTower(p) || IsPump(p) && apart) && p.Automatic).ToList())
            {
                var to=places[p];
                if(IsPump(p) && Clearance.Footing(at.Position+at.Rotation*new Vector3(to.X,to.Y,to.Z)) is float y)to.Y=y-at.Position.y;
                places[p]=to; Fix(p,to);
            }
            Vector3 To(PartDef p)=>at.Position+at.Rotation*new Vector3(places[p].X,places[p].Y,places[p].Z);
            Quaternion Turned(PartDef p)=>at.Rotation*Quaternion.Euler(0,places[p].Turn,0);
            Transform Before(PartDef p)=>now?.Parts.FirstOrDefault(x=>x.Value && x.Key.Kind==p.Kind && x.Key.For==p.For && (p.Terminals==null || p.Terminals.SequenceEqual(x.Key.Terminals))).Value;
            bool Same(Vector3 a,Vector3 b,Quaternion c,Quaternion e)=>(a-b).sqrMagnitude<.03f*.03f && Quaternion.Angle(c,e)<2;
            bool Stands(PartDef p){ var t=Before(p); return t && Same(t.position,To(p),t.rotation,Turned(p)); }
            bool Together(PartDef a,PartDef b)
            {
                if(a.Automatic && b.Automatic)return true;
                foreach(var (pump,row) in new[]{(a,b),(b,a)})
                    if(pump.Kind==PartDef.Outlet && pump.Automatic && row.Kind==PartDef.Group && row.Terminals.Contains(pump.For))return true;
                Transform s=Before(a),t=Before(b);
                if(!s || !t)return false;
                Quaternion was=Quaternion.Inverse(s.rotation),will=Quaternion.Inverse(Turned(a));
                return Same(was*(t.position-s.position),will*(To(b)-To(a)),was*t.rotation,will*Turned(b));
            }
            foreach(var p in d.Parts.Where(p=>!Stands(p)))
            {
                var why=InTheWay(Lay(p,places[p]),track,IsTower(p),now);
                if(why==null && d.Parts.Any(o=>o!=p && !Together(p,o) && Clearance.Clash(p,places[p],o,places[o])))why="It runs into another part";
                if(why!=null)return NameOf(p)+"\n"+why;
            }
            return null;
        }
        static float Flat(Vector3 v){ v.y=0; return v.magnitude; }
        // Height of the ground where the row will stand, against the rails.
        static float? GroundBeside(Spot s)
        {
            foreach(var hit in Physics.RaycastAll(Row(s)+Vector3.up*3,Vector3.down,12,Solid,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance))
            {
                if(hit.collider.GetComponentInParent<TrainCar>())continue;
                float y=hit.point.y-s.Position.y;
                return y>-2 && y<2?y:(float?)null;
            }
            return null;
        }

        static int Solid=>LayerMask.GetMask("Default","Terrain");
        // The first solid thing under the laser that is not part of a vehicle or of a built stop.
        bool Under(out Vector3 point)
        {
            point=default;
            if(!origin)return false;
            foreach(var hit in Physics.RaycastAll(origin.position,origin.forward,Range,Solid,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance))
            {
                if(hit.collider.GetComponentInParent<TrainCar>() || hit.collider.GetComponentInParent<BuiltStop>())continue;
                point=hit.point; return true;
            }
            return false;
        }
        // The player's own stop under the laser, worked out from the shapes of its parts.
        LiveStop StopUnderLaser(out Transform part)
        {
            part=null; LiveStop found=null; float best=Range;
            if(!origin)return null;
            foreach(var live in World.Live.Values)
            {
                if(!live.Root || Flat(live.Root.transform.position-origin.position)>Range+50)continue;
                foreach(var t in live.Parts.Values)
                {
                    if(!t)continue;
                    var ray=new Ray(t.InverseTransformPoint(origin.position),t.InverseTransformDirection(origin.forward));
                    if(!Box(t).IntersectRay(ray,out var d) || d>=best)continue;
                    best=d; found=live; part=t;
                }
            }
            return found;
        }
        Bounds Box(Transform t)=>boxes.TryGetValue(t,out var b)?b:boxes[t]=Builder.Box(t);
        // Tracks and pit stops around the player, refreshed now and then.
        void Nearby()
        {
            var here=PlayerManager.PlayerTransform.position; var me=here-WorldMover.currentMove;
            if(Time.time<nearNext && nearNext<Time.time+10 && (me-nearAt).sqrMagnitude<30*30)return;
            nearNext=Time.time+3; nearAt=me;
            near=Tracks.All.Where(t=>t && RailTrack.GetPointWithinRangeWithYOffset(t,here,Range+40).HasValue).ToList();
            pits=Object.FindObjectsOfType<PitStop>().ToList();
        }

        // ---- Lists ----
        void Open(string title,IEnumerable<Entry> entries,Action back,int at=0)
        {
            Go(Step.List);
            heading=title; list=entries.ToList();
            if(back!=null)list.Add(new Entry{Text="BACK",Do=()=>{ Sound(donor.cancelSound); back(); }});
            index=Mathf.Clamp(at,0,Math.Max(0,list.Count-1));
        }
        void Draw()
        {
            if(list.Count==0)return;
            if(picking && Live!=null)
            {
                var over=StopUnderLaser(out var part)==Live?part:null;
                if(over && over!=aimed && list.FindIndex(x=>x.Show==over) is int i && i>=0){ index=i; message=null; }
                aimed=over;
            }
            var e=list[Mathf.Clamp(index,0,list.Count-1)];
            var marks=held.Count>0?held.Select(h=>h.Object).ToList():picking && Live!=null?picked.Select(i=>Live.Parts[stop.Stop.Parts[i]]).ToList():new List<Transform>();
            if(e.Show && !marks.Contains(e.Show))marks.Add(e.Show);
            Mark(marks,held.Count==0 || problem==null);
            Show(heading+"  "+(index+1)+"/"+list.Count+"\n"+e.Text,e.Action);
        }
        Entry Item(string text,Action go)=>new Entry{Text=text,Do=()=>{ Sound(donor.confirmSound); go(); }};
        void ShowMenu()
        {
            var d=stop.Stop; int n=d.AllTerminals.Count();
            var menu=new List<Entry>{Item("ADD A TERMINAL",()=>ShowAdd()),Item("MOVE PARTS",()=>{ picked.Clear(); aimed=null; ShowMove(); })};
            if(n>1)menu.Add(Item("CHANGE THE ORDER",ShowOrder));
            menu.Add(new Entry{Text="MOVE THE PIT TRIGGER",Do=()=>{ if(Free()){ Sound(donor.confirmSound); Go(Step.Trigger); } }});
            if(n>0)menu.Add(Item("REMOVE A TERMINAL",ShowRemove));
            menu.Add(Item(stop.Original?"PUT IT BACK\nAs it was at first":"SCRAP THE STOP",ShowScrap));
            menu.Add(Item("DONE",()=>{ Reset(); Go(Step.Aim); }));
            Open(d.Name,menu,null);
        }
        void ShowAdd(int at=0)
        {
            var have=new HashSet<DV.ThingTypes.ResourceType>(stop.Stop.AllTerminals.Select(id=>Api.GetTerminal(id).Type));
            var entries=new List<Entry>();
            Entry Buy(string name,List<string> ids,bool ownGroup)
            {
                int price=Economy.Terminals(ids);
                var closed=ids.Select(id=>Api.GetTerminal(id).Licenses?.Missing(Licenses.Has)).FirstOrDefault(k=>k!=null);
                if(closed!=null)return new Entry{Text=name+"\n"+Economy.Text(price)+"\n"+Licenses.Needs(closed),Action="",Do=()=>Say(Licenses.Needs(closed),true)};
                bool enough=Economy.Money>=price;
                return new Entry{Text=name+"\n"+Economy.Text(price)+(enough?"":"\nNot enough money"),Action=enough?"BUY":"",Do=()=>Add(ids,ownGroup)};
            }
            foreach(var t in Api.TerminalDefs.Where(t=>Templates.Has(t) && !have.Contains(t.Type)))entries.Add(Buy(t.Name,new List<string>{t.Id},false));
            // Sets, while at least two of their terminals are missing. A set stands as its own group.
            foreach(var g in Api.TerminalSets)
            {
                var missing=g.Terminals.Where(id=>Templates.Has(Api.GetTerminal(id)) && !have.Contains(Api.GetTerminal(id).Type)).ToList();
                if(missing.Count>1)entries.Add(Buy(g.Name+" ("+missing.Count+")",missing,true));
            }
            if(entries.Count>0 && group!=null)entries.Add(Item("START A NEW GROUP\nThe next terminal stands apart",()=>{ group=null; ShowAdd(); Say("Pick its first terminal",false); }));
            if(entries.Count==0)entries.Add(new Entry{Text="This stop has everything",Action=""});
            Open("ADD",entries,ShowMenu,at);
        }
        bool Free()
        {
            if(Live!=null && !Live.InUse)return true;
            Say("In use. Let go of levers and hoses first",true); return false;
        }
        // Make a change and rebuild. If it cannot be built, the old stop comes back.
        bool Change(Action<StopDef> edit,Spot? to=null,bool grows=true)
        {
            var before=stop.Stop; var d=before.Copy();
            int at=group==null?-1:before.Parts.IndexOf(group);
            try { edit(d); d.Complete(Api.GetTerminal,Api.GetTerminalSet); }
            catch(Exception e){ Say(e.Message,true); return false; }
            var crowded=grows?Encroaches(d,to??Live.Spot,Live):null;
            if(crowded!=null)
            {
                ServiceAPI.Main.Log("Refused at "+before.Id+": "+crowded.Replace("\n",": ")+(crowded.EndsWith("way")?" ("+blamed+")":""));
                Say(crowded,true); return false;
            }
            stop.Stop=d;
            bool ok=World.Place(d,out var why);
            if(!ok){ stop.Stop=d=before; World.Place(before); }
            if(ok)stop.Untouched=false;
            boxes.Clear(); World.Save();
            group=at>=0 && at<d.Parts.Count && d.Parts[at].Kind==PartDef.Group?d.Parts[at]:d.Parts.LastOrDefault(p=>p.Kind==PartDef.Group);
            if(!ok)Say(why,true);
            return ok;
        }
        void Add(List<string> ids,bool ownGroup)
        {
            if(!Free())return;
            int price=Economy.Terminals(ids);
            if(!Economy.Pay(price)){ Say("Not enough money",true); return; }
            int to=ownGroup || group==null?-1:stop.Stop.Parts.IndexOf(group),was=index;
            if(!Change(d=>
            {
                if(to>=0){ d.Parts[to].Terminals.AddRange(ids); return; }
                var g=new PartDef{Kind=PartDef.Group,Terminals=ids.ToList()};
                int after=d.Parts.FindLastIndex(p=>p.Kind==PartDef.Group);
                // Once groups have been moved by hand, a new one goes to the right of the last.
                if(after>=0 && !d.Parts[after].Automatic)Beside(d.Parts[after],g);
                d.Parts.Insert(after<0?d.Parts.TakeWhile(p=>p.Kind!=PartDef.Outlet).Count():after+1,g);
            })){ Economy.Give(price); return; }
            foreach(var id in ids)stop.Paid[id]=Economy.Terminal(id);
            if(to<0)group=stop.Stop.Parts.First(p=>p.Kind==PartDef.Group && p.Terminals.Contains(ids[0]));
            World.Save(); Spent(price);
            ShowAdd(was); Say(ids.Count==1?Api.GetTerminal(ids[0]).Name+" added":ids.Count+" terminals added",false);
        }
        static void Beside(PartDef last,PartDef added)
        {
            Layout.Row(last.Terminals,Builder.Width,Layouts.Space,out _,out var hi);
            // Room for a pump at the end of the last group.
            Fix(added,new Place(last.At[0],last.At[1],last.At[2],last.Turn).Right(hi+1.4f));
        }
        void ShowRemove()=>Open("REMOVE",stop.Stop.AllTerminals.Select(id=>new Entry{Text=Api.GetTerminal(id).Name+"\nBack: "+Back(Paid(id)),Action="REMOVE",Show=Module(id),Do=()=>
        {
            if(!Free())return;
            int paid=Paid(id);
            if(!Change(d=>{ foreach(var g in d.Parts.Where(p=>p.Kind==PartDef.Group))g.Terminals.Remove(id); },null,false))return;
            stop.Paid.Remove(id); Economy.Give(Economy.Refund(paid)); World.Save(); Sound(donor.confirmSound);
            if(stop.Stop.AllTerminals.Any())ShowRemove(); else ShowMenu();
        }}),ShowMenu);
        int Paid(string id)=>stop.Paid.TryGetValue(id,out var v)?v:0;
        static string Back(int paid){ int r=Economy.Refund(paid); return r<=0?"nothing":Economy.Text(r); }
        void ShowScrap()
        {
            int paid=stop.Base+stop.Paid.Values.Sum();
            bool back=stop.Original;
            Open((back?"PUT BACK ":"SCRAP ")+stop.Stop.Name+"?",new[]
            {
                new Entry{Text=back?"NO, KEEP MY CHANGES":"NO, KEEP IT",Do=()=>{ Sound(donor.cancelSound); ShowMenu(); }},
                new Entry{Text=(back?"YES, PUT IT BACK":"YES, SCRAP IT")+"\nMoney back: "+Back(paid),Action=back?"PUT BACK":"SCRAP",Do=()=>
                {
                    if(!Free())return;
                    if(back)World.Restore(stop); else { World.Player.Remove(stop.Stop.Id); World.Remove(stop.Stop.Id); ServiceAPI.Main.Log("Scrapped "+stop.Stop.Id+" ("+stop.Stop.Name+")."); }
                    World.Save();
                    Economy.Give(Economy.Refund(paid)); Sound(donor.confirmSound);
                    Reset(); Go(Step.Aim);
                }}
            },null);
        }
        Transform Module(string id){ var t=Live?.Terminals.FirstOrDefault(x=>x.Terminal.Id==id); return t!=null && t.Object?t.Object.transform:null; }

        // ---- Moving parts ----
        static string NameOf(PartDef p)
        {
            if(p.Kind==PartDef.Selector)return "LOCO SELECTOR";
            if(p.Kind==PartDef.Tanks)return "TANK SELECTOR";
            if(p.Kind==PartDef.Register)return "CASH REGISTER";
            if(p.Kind==PartDef.Group)return p.Terminals.Count==1?Api.GetTerminal(p.Terminals[0]).Name+" TERMINAL":"GROUP OF "+p.Terminals.Count+"\n"+Api.GetTerminal(p.Terminals[0]).Name+" TO "+Api.GetTerminal(p.Terminals[p.Terminals.Count-1]).Name;
            var t=Api.GetTerminal(p.For);
            return t.IsTower?t.Name:t.Outlet==Components.PowerOutlet?"POWER OUTLET":t.Name+" OUTLET";
        }
        // Pick any number of parts, by aiming or from the list, then carry or transform them together.
        void ShowMove(int at=3)
        {
            var live=Live; int n=picked.Count;
            string what=n==1?"1 PART":n+" PARTS";
            var entries=new List<Entry>
            {
                new Entry{Text=n==0?"CARRY\nPick parts first":"CARRY "+what+"\nAim where they go",Action=n==0?"":"PICK UP",Do=()=>{ if(Hold()){ Sound(donor.confirmSound); Go(Step.Carry); } }},
                new Entry{Text=n==0?"TRANSFORM\nPick parts first":"TRANSFORM "+what+"\nMove and turn exactly",Action=n==0?"":"OPEN",Do=()=>{ if(Hold()){ Sound(donor.confirmSound); ShowTransform(0); } }},
                new Entry{Text=n==stop.Stop.Parts.Count?"UNPICK ALL":"PICK ALL",Do=()=>
                {
                    bool all=picked.Count==stop.Stop.Parts.Count; picked.Clear();
                    if(!all)picked.AddRange(Enumerable.Range(0,stop.Stop.Parts.Count));
                    Sound(donor.confirmSound); ShowMove(all?2:0);
                }}
            };
            for(int i=0;i<stop.Stop.Parts.Count;i++)
            {
                int k=i; var p=stop.Stop.Parts[i]; bool on=picked.Contains(i);
                entries.Add(new Entry{Text=(on?"[X] ":"[  ] ")+NameOf(p),Action=on?"UNPICK":"PICK",Show=live.Parts[p],Do=()=>
                {
                    if(!picked.Remove(k))picked.Add(k);
                    Sound(donor.confirmSound); ShowMove(k+3);
                }});
            }
            Open("MOVE",entries,ShowMenu,at);
            picking=true;
        }
        // Take the picked parts in hand. Nothing bumps into them until they are put down.
        bool Hold()
        {
            if(picked.Count==0){ Say("Aim at parts and press to pick them",true); return false; }
            if(!Free())return false;
            var live=Live; var parts=stop.Stop.Parts;
            held.Clear(); switchedOff.Clear();
            foreach(int i in picked)held.Add(new Held{Index=i,Def=parts[i],Object=live.Parts[parts[i]]});
            for(int i=0;i<parts.Count;i++)
                if(!picked.Contains(i) && Follower(stop.Stop,parts[i]) && held.Any(h=>h.Def.Kind==PartDef.Group && h.Def.Terminals.Contains(parts[i].For)))
                    held.Add(new Held{Index=i,Def=parts[i],Object=live.Parts[parts[i]],Follows=true});
            var lead=held[0].Object;
            leadAt=lead.localPosition; turn=Place.Norm(lead.localEulerAngles.y);
            var back=Quaternion.Inverse(Quaternion.Euler(0,turn,0));
            foreach(var h in held)
            {
                h.From=h.Object.localPosition; h.FromTurn=h.Object.localRotation;
                h.Offset=back*(h.From-leadAt); h.OffsetTurn=Place.Norm(h.Object.localEulerAngles.y-turn);
                h.Shape=Clearance.Of(h.Def);
                foreach(var c in h.Object.GetComponentsInChildren<Collider>(true))if(c.enabled){ c.enabled=false; switchedOff.Add(c); }
            }
            checkedTurn=float.NaN; problem=null; grounded=true;
            return true;
        }
        // The last group's pump keeps to its end until it is moved itself.
        static bool Follower(StopDef d,PartDef p)=>p.Kind==PartDef.Outlet && p.Automatic && !(IsPump(p) && Builder.PumpsApart(d)) && !Api.GetTerminal(p.For).IsTower && Builder.Width("outlet:"+p.For).Hi>0
            && d.Parts.FindIndex(x=>x.Kind==PartDef.Group && x.Terminals.Contains(p.For))==d.Parts.FindLastIndex(x=>x.Kind==PartDef.Group);
        // Put the held parts around the lead's place, and see whether they can stand there.
        void SetHeld(bool settle)
        {
            if(held.Any(h=>!h.Object)){ held.Clear(); switchedOff.Clear(); ShowMenu(); return; }
            var root=held[0].Object.parent; var turned=Quaternion.Euler(0,turn,0);
            foreach(var h in held)
            {
                var at=leadAt+turned*h.Offset;
                // Carried over uneven ground, each part finds its own footing.
                if(settle && h!=held[0] && !h.Follows && Clearance.Footing(root.TransformPoint(at)) is float y)at.y=y-root.position.y;
                h.Object.localPosition=at; h.Object.localRotation=Quaternion.Euler(0,turn+h.OffsetTurn,0);
            }
            bool first=float.IsNaN(checkedTurn);
            if(!first && (Time.time<checkNext || (turn==checkedTurn && (leadAt-checkedAt).sqrMagnitude<.0001f)))return;
            checkNext=Time.time+.1f; checkedAt=leadAt; checkedTurn=turn;
            problem=Fits(root);
        }
        string Fits(Transform root)
        {
            foreach(var h in held)
                if(new Vector2(h.Object.localPosition.x,h.Object.localPosition.z).magnitude>Settings.MaxPartDistance)return "Too far from the pit trigger";
            if(!Settings.KeepClear)return null;
            var live=Live;
            var track=Tracks.Around(held[0].Object.position,Settings.MaxPartDistance,near);
            var others=live.Parts.Where(x=>held.All(h=>h.Object!=x.Value)).Select(x=>Clearance.Of(x.Key).Select(b=>b.At(Builder.PlaceOf(live,x.Value))).ToList()).ToList();
            foreach(var h in held)
            {
                var blocks=h.Shape.Select(b=>b.At(Builder.PlaceOf(live,h.Object))).ToList();
                if(others.Any(o=>Clearance.Clash(blocks,o)))return "It runs into another part";
                var why=InTheWay(blocks.Select(b=>b.In(root.position,root.rotation)).ToList(),track,IsTower(h.Def),live);
                if(why!=null)return why;
            }
            return null;
        }
        void Carry()
        {
            if(held.Count==0 || !held[0].Object){ ShowMenu(); return; }
            grounded=Under(out var point);
            if(!grounded){ Mark(held.Select(h=>h.Object).ToList(),false); Show("Aim at the ground\nor press to put it back","CANCEL"); return; }
            leadAt=held[0].Object.parent.InverseTransformPoint(point);
            SetHeld(true);
            if(step!=Step.Carry)return;
            Mark(held.Select(h=>h.Object).ToList(),problem==null);
            Show((problem??"Aim where it goes")+"\nArrows or scroll turn it",problem==null?"PUT DOWN":"");
        }

        // ---- Transform: exact places, in small steps ----
        static readonly float[] metres={.01f,.05f,.1f,.5f,1},degrees={1,5,15,45,90};
        static string Cm(float m)=>m<1?(m*100).ToString("0")+" CM":"1 M";
        float Outward=>leadAt.x<0?-1:1;
        string Value(int a)
        {
            string N(float v)=>v.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+" M";
            return a==0?"ALONG THE TRACK\n"+N(leadAt.z):a==1?"FROM THE TRACK\n"+N(Math.Abs(leadAt.x)):a==2?"HEIGHT\n"+N(leadAt.y):"TURN\n"+turn.ToString("0")+" DEGREES";
        }
        void ShowTransform(int at)
        {
            var entries=new List<Entry>();
            for(int i=0;i<4;i++){ int a=i; entries.Add(new Entry{Text=Value(a),Action="ADJUST",Do=()=>{ Sound(donor.confirmSound); axis=a; Go(Step.Nudge); }}); }
            entries.Add(new Entry{Text="STEP SIZE\n"+Cm(metres[size])+", "+degrees[size]+" DEGREES",Action="CHANGE",Do=()=>{ size=(size+1)%metres.Length; Sound(donor.confirmSound); ShowTransform(4); }});
            entries.Add(new Entry{Text="PUT DOWN HERE"+(problem!=null?"\n"+problem:""),Action=problem==null?"PUT DOWN":"",Do=Drop});
            entries.Add(new Entry{Text="CANCEL\nPut everything back",Do=()=>{ PutBack(); Sound(donor.cancelSound); ShowMove(); }});
            Open("TRANSFORM",entries,null,at);
        }
        void Nudge(int by)
        {
            if(axis==3)turn=Place.Norm(turn+degrees[size]*by);
            else if(axis==0)leadAt.z+=metres[size]*by;
            else if(axis==1)leadAt.x+=metres[size]*by*Outward;
            else leadAt.y+=metres[size]*by;
            message=null; checkedTurn=float.NaN; SetHeld(false);
        }
        void ShowNudge()
        {
            if(held.Count==0 || !held[0].Object){ ShowMenu(); return; }
            Mark(held.Select(h=>h.Object).ToList(),problem==null);
            Show(Value(axis)+(problem!=null?"\n"+problem:"\nArrows or scroll: "+(axis==3?degrees[size]+" degrees":Cm(metres[size]))),"DONE");
        }
        void Drop()
        {
            checkedTurn=float.NaN; SetHeld(step==Step.Carry);
            if(held.Count==0)return;
            if(problem!=null){ if(problem.EndsWith("way"))ServiceAPI.Main.Log("Refused at "+stop.Stop.Id+": "+blamed); Say(problem,true); return; }
            var live=Live;
            // From the first move on, the other parts stay where they stand, except a pump that follows its group.
            var where=held.Where(h=>!h.Follows).ToDictionary(h=>h.Index,h=>Builder.PlaceOf(live,h.Object));
            var follow=held.Where(h=>h.Follows).Select(h=>h.Index).ToList();
            PutBack();
            var now=live.Parts.ToDictionary(x=>stop.Stop.Parts.IndexOf(x.Key),x=>Builder.PlaceOf(live,x.Value));
            bool ok=Change(d=>
            {
                var stay=Enumerable.Range(0,d.Parts.Count).Where(n=>!where.ContainsKey(n) && d.Parts[n].Automatic && !follow.Contains(n) && !Follower(d,d.Parts[n])).ToList();
                foreach(int n in stay)Fix(d.Parts[n],now[n]);
                foreach(var w in where)Fix(d.Parts[w.Key],w.Value);
            });
            var said=message;
            StopUnderLaser(out aimed);
            ShowMove(ok?3+where.Keys.First():0);
            if(ok)Sound(donor.confirmSound); else { message=said; messageUntil=Time.time+2.5f; }
        }
        static void Fix(PartDef p,Place at){ p.At=new[]{at.X,at.Y,at.Z}; p.Turn=at.Turn; }
        void PutBack()
        {
            foreach(var h in held)if(h.Object){ h.Object.localPosition=h.From; h.Object.localRotation=h.FromTurn; }
            foreach(var c in switchedOff)if(c)c.enabled=true;
            held.Clear(); switchedOff.Clear(); problem=null;
        }

        // ---- Moving the trigger: it stays on a track, and nothing else moves ----
        void AimTrigger()
        {
            var live=Live;
            spot=Under(out var point)?Tracks.Nearest(point,5,near):default;
            if(!spot.Valid){ Hide(); problem=null; Show("Aim at a track\nThe other parts stay where they are","BACK"); return; }
            problem=Refuse(spot,live);
            if(problem==null && live.Parts.Values.Any(t=>Flat(t.position-spot.Position)>Settings.MaxPartDistance))problem="Too far from the terminals";
            MarkTrigger(spot.Position,spot.Rotation,problem==null);
            Show("Pit trigger\n"+(problem??"Vehicles stop across it"),problem==null?"PUT HERE":"");
        }
        void UseTrigger()
        {
            if(!spot.Valid){ Sound(donor.cancelSound); ShowMenu(); return; }
            if(problem!=null){ Say(problem,true); return; }
            var live=Live; var to=spot; var back=Quaternion.Inverse(to.Rotation);
            var places=live.Parts.ToDictionary(x=>stop.Stop.Parts.IndexOf(x.Key),x=>
            {
                var at=back*(x.Value.position-to.Position);
                return new Place(at.x,at.y,at.z,Place.Norm((back*x.Value.rotation).eulerAngles.y));
            });
            if(!Change(d=>
            {
                for(int n=0;n<d.Parts.Count;n++)Fix(d.Parts[n],places[n]);
                var at=to.Absolute; d.Track=to.Track.name; d.Distance=to.Distance; d.Position=new[]{at.x,at.y,at.z};
            },to))return;
            Sound(donor.confirmSound); ShowMenu();
        }

        // ---- Order ----
        void ShowOrder()=>Open("ORDER",stop.Stop.AllTerminals.Select(id=>new Entry{Text=Api.GetTerminal(id).Name,Action="PICK",Show=Module(id),Do=()=>
        {
            if(!Free())return;
            ordering=id; Sound(donor.confirmSound); Go(Step.Order);
        }}),ShowMenu);
        // One place left or right, on into the next group at the end of its own.
        bool Shift(int by)
        {
            var id=ordering; var groups=stop.Stop.Parts.Where(p=>p.Kind==PartDef.Group).ToList();
            int g=groups.FindIndex(p=>p.Terminals.Contains(id)),i=groups[g].Terminals.IndexOf(id);
            bool leaves=i+by<0 || i+by>=groups[g].Terminals.Count;
            if(leaves && (g+by<0 || g+by>=groups.Count))return false;
            return Free() && Change(d=>
            {
                var rows=d.Parts.Where(p=>p.Kind==PartDef.Group).ToList();
                rows[g].Terminals.RemoveAt(i);
                if(!leaves)rows[g].Terminals.Insert(i+by,id);
                else rows[g+by].Terminals.Insert(by>0?0:rows[g+by].Terminals.Count,id);
            },null,false);
        }

        // ---- Display, sound and highlights ----
        void Say(string text,bool bad){ message=text; messageUntil=Time.time+2.5f; shown=null; if(bad)Sound(donor.warningSound); }
        void Show(string content,string action)
        {
            if(message!=null && Time.time<messageUntil){ content=message; action=""; } else message=null;
            var key=content+"\u0001"+action;
            if(key==shown || !donor || !donor.display)return;
            shown=key;
            donor.display.SetDisplay(Title,content,action,FontStyles.UpperCase);
        }
        void Sound(AudioClip clip){ if(clip && radio)CommsRadioController.PlayAudioFromRadio(clip,radio.transform); }
        void Spent(int amount)
        {
            var clip=radio.crewVehicleControl?radio.crewVehicleControl.moneyRemovedSound:null;
            Sound(amount>0 && clip?clip:donor.confirmSound);
        }

        readonly List<GameObject> highlights=new List<GameObject>();
        void Hide(int from=0){ for(int i=from;i<highlights.Count;i++)if(highlights[i])highlights[i].SetActive(false); }
        void MarkBox(int n,Vector3 centre,Quaternion turned,Vector3 size,bool good)
        {
            while(highlights.Count<=n)highlights.Add(null);
            var h=highlights[n];
            if(!h)
            {
                if(!donor.trainHighlighter)return;
                h=highlights[n]=Instantiate(donor.trainHighlighter); h.name="ServiceAPI highlight";
                h.transform.SetParent(null);
            }
            var r=h.GetComponentInChildren<MeshRenderer>(true);
            var material=good?builder.validMaterial:builder.invalidMaterial;
            if(r && material && r.sharedMaterial!=material)r.sharedMaterial=material;
            h.transform.SetPositionAndRotation(centre,turned); h.transform.localScale=size;
            if(!h.activeSelf)h.SetActive(true);
        }
        void Mark(Transform part)=>Mark(part?new List<Transform>{part}:new List<Transform>(),true);
        void Mark(List<Transform> parts,bool good)
        {
            int n=0;
            foreach(var part in parts)
            {
                if(!part)continue;
                var b=Box(part);
                MarkBox(n++,part.TransformPoint(b.center),part.rotation,b.size+Vector3.one*.08f,good);
            }
            Hide(n);
        }
        void MarkTrigger(Vector3 at,Quaternion turned,bool good)
        {
            Hide(1);
            MarkBox(0,at+Vector3.up*2.2f,turned,new Vector3(3.2f,4.4f,.4f),good);
        }
    }
}
