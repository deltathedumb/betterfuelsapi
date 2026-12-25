using System;
using System.Collections.Generic;
using System.Linq;
using DV.CabControls;
using DV.CabControls.Spec;
using DV.CashRegister;
using DV.ThingTypes;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // On the root of everything this mod builds or keeps.
    internal sealed class BuiltStop : MonoBehaviour { internal LiveStop Live; }
    // On each free-standing piece.
    internal sealed class BuiltPart : MonoBehaviour { internal PartDef Def; }

    // A terminal in a finished stop, for mods that want to change it.
    public sealed class BuiltTerminal
    {
        public StopDef Stop { get; internal set; }
        public TerminalDef Terminal { get; internal set; }
        public LocoResourceModule Module { get; internal set; }
        public GameObject Object { get; internal set; }
        // The knob's position, or null for a terminal without Options.
        public TerminalOption Option { get; internal set; }
        public TerminalKnob Knob=>Knobs.Of(Module);
        // The license that keeps it locked right now, or null.
        public string MissingLicense=>Licenses.Missing(this);
        // Turn the knob from code. One order has one price, so not while something is in the basket.
        public bool Choose(TerminalOption option,out string reason)
        {
            reason=null;
            if(Terminal.Options==null || Array.IndexOf(Terminal.Options,option)<0)reason="Unknown option";
            else if(!Module)reason="Terminal not connected";
            else if(Module.GetTotalUnitsInBasket()>0)reason="Pay or cancel first";
            else reason=option.Licenses?.Missing(Licenses.Has) is string key?Licenses.Needs(key):Terminal.Refuse?.Invoke(this,option);
            if(reason!=null)return false;
            if(option==Option)return true;
            Option=option; Licenses.Recheck(Module); Prices.Show(this); Api.RaiseChosen(this);
            return true;
        }
    }
    // A stop standing in the world.
    public sealed class LiveStop
    {
        public StopDef Def { get; internal set; }
        public GameObject Root { get; internal set; }
        public PitStopStation Station { get; internal set; }
        public CashRegisterWithModules Register { get; internal set; }
        // Null unless the stop has an oil terminal and a mod uses tank selectors.
        public TankSelector TankSelector { get; internal set; }
        public IReadOnlyList<BuiltTerminal> Terminals { get; internal set; }
        internal Dictionary<PartDef,Transform> Parts=new Dictionary<PartDef,Transform>();
        internal Spot Spot;
        // A lever is running or a hose is in a hand or on a vehicle, so nothing should be rebuilt or carried off.
        internal bool InUse=>Terminals.Any(t=>t.Module && (t.Module.IsFlowing || (t.Module.resourceHose &&
            (t.Module.resourceHose.IsHeldInHand || (t.Module.resourceHose.Socket && t.Module.resourceHose.Socket.GetComponentInParent<TrainCar>())))));
    }

    internal static class Builder
    {
        // The game's cabinets face their local -X. A part faces +Z.
        internal static readonly Quaternion Facing=Quaternion.Euler(0,90,0);
        static readonly Dictionary<string,(float,float)> widths=new Dictionary<string,(float,float)>();

        internal static Transform SelectorOf(PitStopStation station)
        {
            var pit=station.pitstop;
            var t=pit.selectorKnob.transform;
            while(t && !pit.selectedCarText.transform.IsChildOf(t))t=t.parent;
            return t && t!=station.transform?t:throw new InvalidOperationException("The car selector has an unexpected layout");
        }
        // The diesel pump or charger box: the piece under a terminal that holds its hose.
        internal static Transform HoseOf(LocoResourceModule m)
        {
            var plug=m.resourceHose?m.resourceHose:m.GetComponentInChildren<PluggableObject>(true);
            if(!plug)return null;
            var t=plug.transform;
            while(t.parent && t.parent!=m.transform)t=t.parent;
            return t.parent?t:null;
        }

        // Mesh extent of a piece to the player's left and right of its origin. Glare and hoses don't count.
        static (float,float) Measure(Transform piece,params Transform[] without)
        {
            float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
            foreach(var mf in piece.GetComponentsInChildren<MeshFilter>(true))
            {
                if(!mf.sharedMesh)continue;
                bool counts=true;
                for(var x=mf.transform;counts && x && x!=piece;x=x.parent)
                    counts=!without.Contains(x) && x.gameObject.activeSelf && !x.GetComponent<LampControl>() && !x.GetComponent<PluggableObject>() && !x.GetComponent<PropHose>();
                if(!counts)continue;
                var b=mf.sharedMesh.bounds;
                for(int i=0;i<8;i++)
                {
                    var corner=b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                    float right=-piece.InverseTransformPoint(mf.transform.TransformPoint(corner)).z;
                    lo=Mathf.Min(lo,right); hi=Mathf.Max(hi,right);
                }
            }
            return lo<hi?(lo,hi):(-.17f,.17f);
        }
        internal static (float Lo,float Hi) Width(string piece)
        {
            if(widths.TryGetValue(piece,out var w))return w;
            var source=Source(piece,out _,out var without);
            w=source?Measure(source,without):(0,.1f);
            return widths[piece]=w;
        }
        internal static void OutletReach(string outlet,out float left,out float right)
        {
            var piece=Components.Outlet(outlet);
            if(!piece)throw new InvalidOperationException("The game's "+outlet+" has not loaded yet");
            // Measured from its own origin, which is a little beside the terminal's.
            var (lo,hi)=Measure(piece); float at=-piece.parent.InverseTransformPoint(piece.position).z;
            left=at+lo; right=at+hi;
        }
        // Where the game puts a tower around its pit trigger.
        internal static Place Tower(string terminal)
        {
            Split(terminal,out var id,out var model); var t=Templates.For(Api.GetTerminal(id),model);
            var pit=t.Station.pitstop.transform; var root=t.Copy.transform;
            var turn=Quaternion.Inverse(Quaternion.LookRotation(Level(pit.forward),Vector3.up));
            var at=turn*(root.position-pit.position);
            return new Place(at.x,at.y+t.AboveRail,at.z,(turn*root.rotation).eulerAngles.y);
        }
        // A terminal's ID, with @ and a tower's look when it has one.
        static void Split(string key,out string id,out string model){ int i=key.IndexOf('@'); id=i<0?key:key.Substring(0,i); model=i<0?null:key.Substring(i+1); }
        static Vector3 Level(Vector3 v){ v.y=0; return v.normalized; }
        // Ground height of a row against the rails, as at the game's own stops.
        internal static float Ground
        {
            get { var m=Templates.Main; return SelectorOf(m.Station).position.y-m.Station.pitstop.transform.position.y+m.AboveRail; }
        }
        // A tower keeps clear of the other parts. With a test of its own, a caller can keep it clear of the world as well.
        internal static Dictionary<PartDef,Place> Arrange(StopDef d,Func<PartDef,Place,bool> blocked=null)=>
            Layout.Arrange(d,Width,Api.GetTerminal,Tower,Layouts.Space,d.Ground??Ground,
                (p,at,others)=>others.Any(o=>Clearance.Clash(p,at,o.Key,o.Value)) || (blocked!=null && blocked(p,at)),Layouts.Pumps);
        // Whether the layout has places of its own for the pumps of a stop. If not, they go along with their terminals.
        internal static bool PumpsApart(StopDef d)=>Layouts.Pumps(new PumpRow(new[]{Width("outlet:diesel")},d.Left,d.Ground??Ground)).Count>0;
        // The game's own piece behind a name used in the layout, how it is turned in its part, and what under it is not part of it.
        internal static Transform Source(string piece,out Quaternion turn,out Transform[] without)
        {
            turn=Facing; without=Array.Empty<Transform>();
            if(piece=="selector")return SelectorOf(Templates.Main.Station);
            if(piece=="register")return Templates.Main.Register.transform;
            bool outlet=piece.StartsWith("outlet:");
            Split(outlet?piece.Substring(7):piece,out var id,out var model);
            var t=Api.GetTerminal(id); var from=Templates.For(t,model); var m=from.Module(t.Type);
            if(outlet && t.IsTower)
            {
                turn=Quaternion.identity;
                without=new[]{from.Station.transform,from.Register.transform,m.transform}.Concat(from.Copy.GetComponentsInChildren<Transform>(true).Where(x=>x.name.StartsWith(Templates.PlateName))).ToArray();
                return from.Copy.transform;
            }
            var hose=HoseOf(m);
            if(outlet)return t.HasOutlet?Components.Outlet(t.Outlet):null;
            if(hose)without=new[]{hose};
            return m.transform;
        }

        static void Put(Transform t,Transform parent,Vector3 at,Quaternion turn){ t.SetParent(parent,false); t.localPosition=at; t.localRotation=turn; t.localScale=Vector3.one; }

        internal static LiveStop Build(StopDef d)
        {
            if(!Templates.Ready)throw new InvalidOperationException("The game's service stops have not loaded yet");
            d.Complete(Api.GetTerminal,Api.GetTerminalSet);   // Other mods may have changed what a terminal has since it was read.
            var spot=Tracks.Find(d);
            if(!spot.Valid)throw new InvalidOperationException("Track not found: "+(d.Track??"no name"));
            foreach(var id in d.AllTerminals)
                if(!Templates.Has(Api.GetTerminal(id)))throw new InvalidOperationException("The game has no "+Api.GetTerminal(id).Resource+" terminal to copy");
            var places=Arrange(d);

            var root=new GameObject("ServiceAPI.Stop."+d.Id);
            root.SetActive(false);
            var scrap=new List<GameObject>();   // What is left of the copies once the pieces are out.
            var live=new LiveStop{Def=d,Root=root,Spot=spot};
            root.AddComponent<BuiltStop>().Live=live;
            try
            {
                root.transform.SetParent(WorldMover.OriginShiftParent,false);
                root.transform.SetPositionAndRotation(spot.Position,spot.Rotation);
                Transform Part(PartDef p)
                {
                    var go=new GameObject(p.Kind+(p.For!=null?" "+p.For:""));
                    var at=places[p];
                    Put(go.transform,root.transform,new Vector3(at.X,at.Y,at.Z),Quaternion.Euler(0,at.Turn,0));
                    go.AddComponent<BuiltPart>().Def=p;
                    live.Parts[p]=go.transform;
                    return go.transform;
                }
                var main=Templates.Clone(Templates.Main.Copy,root.transform); scrap.Add(main);
                var station=main.GetComponentInChildren<PitStopStation>(true);
                var register=main.GetComponentInChildren<CashRegisterWithModules>(true);
                live.Station=station; live.Register=register;
                var selector=SelectorOf(station);
                // The trigger, on the track. Its cabinet goes to its own part below.
                Put(station.transform,root.transform,Vector3.zero,Quaternion.identity);
                Put(selector,Part(d.Parts.First(p=>p.Kind==PartDef.Selector)),Vector3.zero,Facing);
                var pit=station.pitstop.transform;
                pit.localPosition=new Vector3(0,Templates.Main.AboveRail,0); pit.localRotation=Quaternion.identity;
                Put(register.transform,Part(d.Parts.First(p=>p.Kind==PartDef.Register)),Vector3.zero,Facing);
                var tanks=d.Parts.FirstOrDefault(p=>p.Kind==PartDef.Tanks);
                if(tanks!=null)
                {
                    live.TankSelector=Components.MakeTankSelector(station,Part(tanks));
                    Put(live.TankSelector.Root.transform,live.Parts[tanks],Vector3.zero,Facing); live.TankSelector.Root.SetActive(true);
                }
                if(d.Plate!=StopDef.NoPlate)Plate(root.transform,spot,d.Plate);

                var modules=new List<LocoResourceModule>();
                var built=new List<BuiltTerminal>();
                foreach(var group in d.Parts.Where(p=>p.Kind==PartDef.Group))
                {
                    var part=Part(group);
                    var row=Layout.Row(group.Terminals,Width,Layouts.Space,out _,out _);
                    for(int i=0;i<group.Terminals.Count;i++)
                    {
                        var t=Api.GetTerminal(group.Terminals[i]);
                        var from=main; var outlet=d.Parts.FirstOrDefault(p=>p.Kind==PartDef.Outlet && p.For==t.Id);
                        if(t.IsTower){ from=Templates.Clone(Templates.For(t,outlet?.Model).Copy,root.transform); }
                        var module=from.GetComponentsInChildren<LocoResourceModule>(true).First(m=>m.resourceType==t.Type);
                        var hose=HoseOf(module);
                        Put(module.transform,part,new Vector3(-row[i],0,0),Facing);
                        // The game's own outlet for this resource, or a copy of another for a fuel that has none.
                        if(hose && outlet!=null && t.Outlet==Components.SpoutOf(t.Type))Put(hose,Part(outlet),Vector3.zero,Facing);
                        else
                        {
                            if(hose){ module.resourceHose=null; Object.DestroyImmediate(hose.gameObject); }
                            if(outlet!=null && !t.IsTower)Put(Components.Equip(module,t.Outlet,Part(outlet)).transform,live.Parts[outlet],Vector3.zero,Facing);
                        }
                        if(t.IsTower)
                        {
                            // What remains of the copy is the tower with its spout. It needs no stop of its own.
                            Object.DestroyImmediate(from.GetComponentInChildren<PitStopStation>(true).gameObject);
                            Object.DestroyImmediate(from.GetComponentInChildren<CashRegisterWithModules>(true).gameObject);
                            foreach(var b in from.GetComponentsInChildren<BuiltStop>(true))Object.DestroyImmediate(b);
                            // The game's coal towers stand with a plate for their own trigger. Here the plate stays with the stop.
                            foreach(var x in from.GetComponentsInChildren<Transform>(true).Where(x=>x.name.StartsWith(Templates.PlateName)).ToList())
                                if(x)Object.DestroyImmediate(x.gameObject);
                            from.name="Tower";
                            Put(from.transform,Part(outlet),Vector3.zero,Quaternion.identity);
                            from.SetActive(true);
                        }
                        modules.Add(module);
                        built.Add(new BuiltTerminal{Stop=d,Terminal=t,Module=module,Object=module.gameObject,Option=t.Options?[0]});
                    }
                }
                foreach(var s in scrap)Object.DestroyImmediate(s);
                scrap.Clear();
                station.locoResourceModules.resourceModules=modules.ToArray();
                register.registerModules=modules.ToArray();
                live.Terminals=built;
                foreach(var b in built)
                {
                    Prices.Set(b); Licenses.Watch(b); Icons.Watch(b);
                    try { b.Terminal.Built?.Invoke(b); } catch(Exception e){ Main.WarnOnce("Terminal "+b.Terminal.Id+": "+e.Message); }
                }
                root.SetActive(true);
                // Most controls set themselves up. These are the ones that already had, in the copied original.
                Components.Spawn(root);
                // A knob that can't be made leaves the terminal with its first option.
                foreach(var b in built)
                    try { Knobs.AddOptions(b,station.pitstop); } catch(Exception e){ Main.WarnOnce("Knob on "+b.Terminal.Id+": "+e.Message); }
                return live;
            }
            catch
            {
                foreach(var s in scrap)if(s)Object.Destroy(s);
                Object.Destroy(root);
                throw;
            }
        }
        // The striped plate with the grate, where vehicles stop. It belongs to the trigger, so it is always on the track.
        const float PlateHeight=-.34f;   // Against the track's own line. The game's are at -0.30 to -0.41.
        static void Plate(Transform root,Spot spot,string kind)
        {
            var from=Templates.Plate(kind);
            if(!from){ Main.WarnOnce("The game has no striped plate to copy"); return; }
            var plate=Object.Instantiate(from.gameObject,root,false).transform;
            plate.name="Plate"; plate.localScale=Vector3.one; plate.gameObject.SetActive(true);
            // Along the rails under it, uphill and downhill too.
            Vector3 a=Tracks.At(spot.Track,spot.Distance-2.5).Position,b=Tracks.At(spot.Track,spot.Distance+2.5).Position;
            var turn=(b-a).sqrMagnitude>1?Quaternion.LookRotation(b-a,Vector3.up):spot.Rotation;
            plate.SetPositionAndRotation(spot.Position+turn*Vector3.up*PlateHeight,turn);
        }
        // Take a stop down. Its hoses are let go first, so none is left on a vehicle.
        internal static void Demolish(LiveStop live)
        {
            if(live==null || !live.Root)return;
            foreach(var t in live.Terminals)
                try { var hose=t.Module?t.Module.resourceHose:null; if(hose && hose.Socket)hose.Unplug(); } catch(Exception e){ Main.WarnOnce("Hose: "+e.Message); }
            live.Root.SetActive(false);
            Object.Destroy(live.Root);
        }
        // The place of a part as it stands now, in the trigger's frame.
        internal static Place PlaceOf(LiveStop live,Transform part)
        {
            var at=part.localPosition;
            return new Place(at.x,at.y,at.z,Place.Norm(part.localEulerAngles.y));
        }
        // A level box around what a part looks like, in the part's own frame.
        internal static Bounds Box(Transform part)
        {
            Bounds? box=null;
            foreach(var mf in part.GetComponentsInChildren<MeshFilter>())
            {
                if(!mf.sharedMesh || mf.GetComponentInParent<PluggableObject>() || mf.GetComponent<PropHose>() || mf.GetComponentInParent<LampControl>())continue;
                var b=mf.sharedMesh.bounds;
                for(int i=0;i<8;i++)
                {
                    var p=part.InverseTransformPoint(mf.transform.TransformPoint(b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1))));
                    if(box==null)box=new Bounds(p,Vector3.zero); else { var x=box.Value; x.Encapsulate(p); box=x; }
                }
            }
            return box??new Bounds(Vector3.up,new Vector3(.4f,2,.4f));
        }
    }
}
