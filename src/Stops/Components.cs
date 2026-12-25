using System;
using System.Collections.Generic;
using System.Linq;
using DV.CabControls;
using DV.CabControls.Spec;
using DV.CashRegister;
using DV.ThingTypes;
using TMPro;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // The pieces every service stop is made of. Each is a copy of the game's own.
    //   Terminal: a lever cabinet for one fuel or repair. Alone, with a hose outlet, or with a tower, and with or without a
    //   selector knob. Outlets and towers belong to one terminal and are never shared.
    public static class Components
    {
        public const string CashRegister="CashRegister",LocoSelector="LocoSelector",TankSelector="TankSelector",Terminal="Terminal",
            CoalTower="CoalTower",WaterTower="WaterTower",DieselOutlet="DieselOutlet",PowerOutlet="PowerOutlet";
        // For a terminal that fills with the lever alone.
        public const string None="None";
        internal static readonly string[] Spouts={DieselOutlet,PowerOutlet,CoalTower,WaterTower,None};
        internal static bool IsTower(string spout)=>spout==CoalTower || spout==WaterTower;
        // What the game gives a resource.
        internal static string SpoutOf(ResourceType r)=>r==ResourceType.Fuel?DieselOutlet:r==ResourceType.ElectricCharge?PowerOutlet:r==ResourceType.Coal?CoalTower:r==ResourceType.Water?WaterTower:None;

        // The game's terminal whose hose an outlet is a copy of.
        static LocoResourceModule Donor(string outlet)=>Templates.Ready?Templates.Main.Module(outlet==PowerOutlet?ResourceType.ElectricCharge:ResourceType.Fuel):null;
        internal static Transform Outlet(string outlet){ var m=Donor(outlet); return m?Builder.HoseOf(m):null; }
        internal static bool Has(string spout)=>spout==None || (spout==CoalTower?Templates.Coal!=null && Templates.Coal.Copy:spout==WaterTower?Templates.Water!=null && Templates.Water.Copy:(bool)Outlet(spout));

        // Give a terminal a hose of its own. The copy is under parent, or beside the terminal where the game has it.
        internal static GameObject Equip(LocoResourceModule terminal,string outlet,Transform parent=null)
        {
            if(outlet!=DieselOutlet && outlet!=PowerOutlet)throw new ArgumentException("Outlet must be DieselOutlet or PowerOutlet");
            var donor=Donor(outlet); var from=donor?Builder.HoseOf(donor):null;
            if(!from)throw new InvalidOperationException("The game's "+outlet+" has not loaded yet");
            var copy=Templates.Clone(from.gameObject,parent?parent:terminal.transform);
            copy.name="ServiceAPI."+outlet;
            if(!parent)
            {
                copy.transform.localPosition=donor.transform.InverseTransformPoint(from.position);
                copy.transform.localRotation=Quaternion.Inverse(donor.transform.rotation)*from.rotation;
            }
            Templates.Clean(copy);
            terminal.resourceHose=copy.GetComponentInChildren<PluggableObject>(true);
            terminal.hoseSocketTag=donor.hoseSocketTag;
            // The terminal's own flow sound, through the hose.
            if(!terminal.plugConnectionAudioLayered)terminal.plugConnectionAudioLayered=terminal.flowAudioLayered;
            copy.SetActive(true);
            return copy;
        }
        // Wake up the controls in a copy that has just been switched on.
        internal static void Spawn(GameObject copy)
        {
            foreach(var spec in copy.GetComponentsInChildren<ControlSpec>(true))
                if(spec.gameObject.activeInHierarchy && !spec.GetComponent<ControlImplBase>())ControlsInstantiatorBase.Instance.Spawn(spec);
        }

        // ---- Tank selector ----
        // A loco selector's cabinet with a screen and knob of its own, and nothing of the pit trigger behind it.
        internal static TankSelector MakeTankSelector(PitStopStation station,Transform parent)
        {
            var from=Templates.Main.Station; var pit=from.pitstop; var scope=Builder.SelectorOf(from);
            string Path(Transform t){ var parts=new List<string>(); for(;t && t!=scope;t=t.parent)parts.Insert(0,t.name); return string.Join("/",parts); }
            var copy=Templates.Clone(scope.gameObject,parent);
            try
            {
                copy.name="ServiceAPI.TankSelector";
                foreach(var c in copy.GetComponentsInChildren<Component>(true))
                    if(c is PitStop || c is PitStopStation || c is CashRegisterBase || (c is Collider hit && hit.isTrigger))Object.DestroyImmediate(c);
                Templates.Clean(copy);
                Knobs.OwnHoverZones(copy,scope);
                TextMeshPro Text(TextMeshPro t)=>t && t.transform.IsChildOf(scope)?copy.transform.Find(Path(t.transform))?.GetComponent<TextMeshPro>():null;
                var made=new TankSelector{Station=station,Root=copy,Screen=Text(pit.selectedCarText),Title=Text(pit.locoInRangeText),Error=pit.errorSound};
                if(!made.Screen)throw new InvalidOperationException("The copied selector has no screen");
                var service=Text(pit.manualServiceText); if(service)service.text="";
                if(made.Title)made.Title.text="FLUID TANK";
                made.Text="NO VEHICLE";
                copy.AddComponent<KnobPart>().Turned=by=>made.Turn(by);
                return made;
            }
            catch{ Object.Destroy(copy); throw; }
        }
    }

    // A second selector cabinet beside the loco selector, to choose between the tanks of the selected vehicle. It only shows
    // and passes on what the mod behind it tells it.
    public sealed class TankSelector
    {
        public PitStopStation Station { get; internal set; }
        public GameObject Root { get; internal set; }
        internal TextMeshPro Screen,Title;
        internal AudioClip Error;
        public string Text { get=>Screen?Screen.text:""; set{ if(Screen)Screen.text=value??""; } }
        // 1 or -1 for each notch of its knob.
        public event Action<int> Turned;
        internal void Turn(int by)=>Turned?.Invoke(by);
        // Show why nothing changed, with the game's error sound.
        public void Refuse(string reason)
        {
            if(Error && Root)AudioSource.PlayClipAtPoint(Error,Root.transform.position);
            Text=reason;
        }
    }
}
