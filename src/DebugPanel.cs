using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using System.Linq;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using LocoSim.Implementations;
using LocoSim.Resources;
using UnityEngine;
using UnityModManagerNet;

namespace BetterFuelsApi
{
    // Debug controls in a window over the game, shown while Alt is held. Turned on from the BetterFuelsApi entry
    // of the Unity Mod Manager window; that choice is the only thing written to disk (debug-panel.on in the mod folder).
    // Hold Alt to show the window and free the mouse. Tick "Lock open" to keep it on screen after Alt is released;
    // the mouse then goes back to the game, and holding Alt again makes the window clickable.
    // Changes go into the car and stock state the game already saves.
    internal static class DebugPanel
    {
        static TrainCar picked;
        static readonly Dictionary<string,int> choice=new Dictionary<string,int>();
        static string note="";
        static GameObject host;
        const string Flag="debug-panel.on";

        static string FlagPath(UnityModManager.ModEntry e)=>e?.Path==null?null:System.IO.Path.Combine(e.Path,Flag);
        internal static bool Enabled { get; private set; }

        // Called from Main.Load. Reads the saved choice; creates nothing until the game is running and it is on.
        internal static void Start(UnityModManager.ModEntry entry)
        {
            try { var path=FlagPath(entry); Enabled=path!=null && System.IO.File.Exists(path); }
            catch { Enabled=false; }
        }

        internal static void OnGUI(UnityModManager.ModEntry entry)
        {
            bool on=GUILayout.Toggle(Enabled," Debug panel: hold Alt in game to show it (for testing; changes are not undone)");
            if(on==Enabled)return;
            Enabled=on;
            try
            {
                var path=FlagPath(entry);
                if(path!=null){ if(on)System.IO.File.WriteAllText(path,"Delete this file or untick the box in UMM to turn the debug panel off.\n"); else if(System.IO.File.Exists(path))System.IO.File.Delete(path); }
            }
            catch(Exception e){ Main.WarnOnce("Debug panel setting not saved: "+e.Message); }
            if(on)Ensure();
            else if(host){ UnityEngine.Object.Destroy(host); host=null; }
        }

        // The overlay object, created on first use and kept across scene loads.
        internal static void Ensure()
        {
            if(!Enabled || host)return;
            host=new GameObject("BetterFuelsApi debug panel");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<DebugOverlay>();
        }

        internal sealed class DebugOverlay : MonoBehaviour
        {
            bool locked,freed;
            CursorLockMode savedLock;
            bool savedVisible;
            Rect window=new Rect(20,20,980,620);
            Vector2 scroll;
            static bool Alt => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool Visible => Alt || locked;

            void LateUpdate()
            {
                // Free the mouse only while Alt is held, every frame, since the game re-locks it.
                if(Alt)
                {
                    if(!freed){ savedLock=Cursor.lockState; savedVisible=Cursor.visible; freed=true; }
                    Cursor.lockState=CursorLockMode.None;
                    Cursor.visible=true;
                }
                else Release();
            }
            void Release()
            {
                if(!freed)return;
                freed=false;
                Cursor.lockState=savedLock;
                Cursor.visible=savedVisible;
            }
            void OnDisable()=>Release();

            void OnGUI()
            {
                if(!Visible)return;
                GUI.enabled=Alt;   // Locked open without Alt: visible, not clickable.
                window=GUILayout.Window(0x42465041,window,Body,"BetterFuelsApi debug  (hold Alt to use)");
                GUI.enabled=true;
            }
            void Body(int id)
            {
                GUI.enabled=Alt;
                GUILayout.BeginHorizontal();
                locked=GUILayout.Toggle(locked," Lock open (stays on screen after Alt is released)");
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                scroll=GUILayout.BeginScrollView(scroll,GUILayout.Height(window.height-60));
                try { Draw(); }
                catch(Exception e){ GUILayout.Label("Debug controls failed: "+e.Message); Main.WarnOnce("Debug controls: "+e); }
                GUILayout.EndScrollView();
                GUI.DragWindow(new Rect(0,0,10000,22));
            }
        }

        static void Draw()
        {
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            bool effects=GUILayout.Toggle(FuelEffects.Automatic," Automatic engine effects");
            if(effects!=FuelEffects.Automatic)Api.SetAutomaticEngineEffects(effects);
            bool sounds=GUILayout.Toggle(EngineSounds.Automatic," Automatic engine sounds");
            if(sounds!=EngineSounds.Automatic)Api.SetAutomaticEngineSounds(sounds);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            var player=PlayerManager.Car;
            var car=picked && player && player.trainset!=null && player.trainset.cars.Contains(picked)?picked:player;
            if(!car)
            {
                GUILayout.Label("Get on a vehicle to see its tanks.");
                Station();
                return;
            }
            Cars(player,car);
            Vehicle(car);
            Station();
            if(note.Length>0)GUILayout.Label(note);
        }

        // Every car of the player's trainset, for working on a tender or tank car without walking to it.
        static void Cars(TrainCar player,TrainCar car)
        {
            var set=player.trainset?.cars;
            if(set==null || set.Count<2)return;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Car:",GUILayout.Width(40));
            foreach(var c in set.Where(x=>x).Take(12))
            {
                string name=c.ID+(c==player?"*":"");
                if(GUILayout.Toggle(c==car,name,"Button",GUILayout.ExpandWidth(false)) && c!=car)picked=c;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        static void Vehicle(TrainCar car)
        {
            GUILayout.Space(6);
            var (fuel,part)=EngineSounds.Current(car);
            var fx=Api.GetEngineEffects(car);
            GUILayout.Label(car.ID+" ("+(car.carLivery?car.carLivery.id:"?")+")  engine fuel: "+(fuel==null?"standard":fuel.Name+" "+(part*100).ToString("0")+"%")+
                "  power "+fx.Power.ToString("0.00")+"  use "+fx.Consumption.ToString("0.00")+"  wear "+fx.Wear.ToString("0.00")+
                "  heat "+fx.Heat.ToString("0.00")+"  start "+fx.Starting.ToString("0.00")+"  emissions "+fx.Emissions.ToString("0.00"));

            var stores=Stores(car);
            if(stores.Count==0){ GUILayout.Label("This car has no tanks."); return; }
            foreach(var s in stores)Row(car,s);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Fill all",GUILayout.Width(90)))foreach(var s in stores)Set(car,s,s.Capacity,null);
            if(GUILayout.Button("Empty all",GUILayout.Width(90)))foreach(var s in stores)Set(car,s,0,null);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        sealed class Store
        {
            internal string Key,Label,Group,Unit="";
            internal List<ResourceContainer> Containers;
            internal ResourceContainerType Kind;
            internal Tank Custom;
            internal FluidReservoir Fluid;
            internal List<FuelType> Grades=new List<FuelType>();   // null entry = the group's standard resource
            internal float Amount => Custom?.Amount ?? Fluid?.Amount ?? Containers.Where(c=>c!=null && c.resourceType==Kind).Sum(c=>c.amountReadOut.Value);
            internal float Capacity => Custom?.Capacity ?? Fluid?.Capacity ?? Containers.Where(c=>c!=null && c.resourceType==Kind).Sum(c=>c.capacity);
        }

        static List<Store> Stores(TrainCar car)
        {
            var list=new List<Store>();
            var containers=car.SimController?car.SimController.resourceContainerController?.resourceContainers:null;
            if(containers!=null)
                foreach(var kind in containers.Where(c=>c!=null).Select(c=>c.resourceType).Distinct())
                {
                    ResourceType type;
                    try { type=kind.ConvertToDVResource(); } catch { continue; }
                    var group=Rules.Stock.FirstOrDefault(x=>x.Value==type).Key;
                    var s=new Store{Key="n:"+kind,Containers=containers,Kind=kind,Group=group,
                        Label=Api.GetGroup(group)?.StandardNameFor(car) ?? type.ToString().ToUpperInvariant()};
                    if(!(s.Capacity>0))continue;
                    s.Grades.Add(null);
                    // Native containers hold the standard resource and grades without a circuit of their own.
                    if(group!=null)s.Grades.AddRange(Api.GetFuelGroup(group).Where(f=>f.Circuit==null && f.RefuseFor(car)==null).OrderBy(f=>f.Id,StringComparer.Ordinal));
                    list.Add(s);
                }
            foreach(var t in Api.TanksOf(car))
                list.Add(new Store{Key="t:"+t.Fuel.Id,Custom=t,Label=t.Fuel.Name,Unit=t.Fuel.Unit,Grades={t.Fuel}});
            foreach(var r in Api.ReservoirsOf(car))
            {
                var s=new Store{Key="r:"+r.Circuit,Fluid=r,Label=r.Circuit+" (life "+r.ServiceLife.ToString("0.00")+")",Unit="L"};
                s.Grades.AddRange(Api.RegisteredFuels.Where(f=>f.Circuit==r.Circuit).OrderBy(f=>f.Id,StringComparer.Ordinal));
                if(s.Grades.Count>0)list.Add(s);
            }
            return list;
        }

        static void Row(TrainCar car,Store s)
        {
            float amount=s.Amount,cap=s.Capacity;
            choice.TryGetValue(s.Key,out var i);
            if(i>=s.Grades.Count)i=0;
            var grade=s.Grades[i];
            GUILayout.BeginHorizontal();
            GUILayout.Label(s.Label,GUILayout.Width(170));
            GUILayout.Label(amount.ToString("0.#")+" / "+cap.ToString("0.#")+" "+s.Unit,GUILayout.Width(150));
            if(s.Grades.Count>1 && GUILayout.Button("Fill with: "+(grade==null?"standard":grade.Name),GUILayout.Width(190)))
                choice[s.Key]=(i+1)%s.Grades.Count;
            else if(s.Grades.Count<=1)GUILayout.Label("",GUILayout.Width(190));
            foreach(var (text,frac) in new[]{("Empty",0f),("25%",.25f),("50%",.5f),("Full",1f)})
                if(GUILayout.Button(text,GUILayout.Width(60)))Set(car,s,cap*frac,grade);
            if(GUILayout.Button("-10%",GUILayout.Width(50)))Set(car,s,amount-cap*.1f,grade);
            if(GUILayout.Button("+10%",GUILayout.Width(50)))Set(car,s,amount+cap*.1f,grade);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        // Fill with the chosen grade or withdraw, physically, as a terminal would.
        static void Set(TrainCar car,Store s,float target,FuelType grade)
        {
            float cap=s.Capacity,before=s.Amount;
            target=Mathf.Clamp(target,0,cap);
            float delta=target-before;
            if(Math.Abs(delta)<1e-4f)return;
            if(s.Custom!=null){ s.Custom.Restore(target); note=s.Label+" set to "+target.ToString("0.#"); return; }
            if(s.Fluid!=null)
            {
                if(delta<0)s.Fluid.Consume(-delta);
                else if(!s.Fluid.TryFill(grade??s.Grades[0],delta)){ note="Could not fill "+s.Label; return; }
                note=s.Label+" set to "+s.Fluid.Amount.ToString("0.#");
                return;
            }
            if(delta<0){ Draining.RemovePhysical(s.Containers,c=>c!=null && c.resourceType==s.Kind,-delta); note=s.Label+" lowered to "+s.Amount.ToString("0.#"); return; }
            float added=0;
            try
            {
                Api.FillingGrade=grade;
                foreach(var c in s.Containers)
                {
                    if(c==null || c.resourceType!=s.Kind)continue;
                    float n=Math.Min(delta-added,c.capacity-c.amountReadOut.Value);
                    if(n<=0)continue;
                    c.refillExtIn.ExternalValueUpdate(n);
                    added+=n;
                    if(added>=delta)break;
                }
            }
            finally { Api.FillingGrade=null; }
            if(s.Group!=null)EngineSounds.Delivered(car,s.Group,grade?.Id,before,added);
            note=s.Label+" filled to "+s.Amount.ToString("0.#")+" with "+(grade==null?"standard":grade.Name);
        }

        // Stock at the yard nearest the player, when a mod manages stock.
        static void Station()
        {
            if(PlayerManager.PlayerTransform==null)return;
            var yard=Locations.Yard(PlayerManager.PlayerTransform.position);
            if(string.IsNullOrEmpty(yard))return;
            var grades=Api.RegisteredFuels.Where(f=>f.Dedicated && f.OfferedAt(yard)).OrderBy(f=>f.Group).ThenBy(f=>f.Id,StringComparer.Ordinal).ToList();
            GUILayout.Space(6);
            GUILayout.Label("Nearest yard: "+yard+(grades.Count==0?" (sells no yard grades)":""));
            foreach(var f in grades)
            {
                var stock=Api.GetStock(yard,f.Id);
                GUILayout.BeginHorizontal();
                GUILayout.Label(f.Name,GUILayout.Width(170));
                GUILayout.Label(stock.HasValue?stock.Value.ToString("0")+" "+f.Unit:"unlimited",GUILayout.Width(150));
                if(stock.HasValue && Api.CanSetStock)
                {
                    if(GUILayout.Button("Empty",GUILayout.Width(60)))Api.SetStock(yard,f.Id,0);
                    if(GUILayout.Button("Full",GUILayout.Width(60)))Api.SetStock(yard,f.Id,float.MaxValue);
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }
        }
    }
}
