using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityModManagerNet;

namespace ServiceAPI
{
    public sealed class DifficultyCost { public string Difficulty; public BuildCost Cost; }
    public sealed class TerminalPrice { public string Id; public float Price; }

    // Not named ModSettings: the file cannot be written when it shares that name with its base class.
    public sealed class StopSettings : UnityModManager.ModSettings
    {
        public bool RadioBuilding=false;
        public bool EditExisting=true;
        public float StopPrice=20000;
        public float RefundPercent=50;
        public float MaxPartDistance=40;
        public float MinStopSpacing=15;
        // Developer controls: what the comms radio refuses.
        public bool StraightOnly=true;
        public bool KeepClear=true;
        // The window for testing fuels, shown while Alt is held.
        public bool DebugPanel=false;
        public List<DifficultyCost> Costs=new List<DifficultyCost>();
        public List<TerminalPrice> Prices=new List<TerminalPrice>();
        public override void Save(UnityModManager.ModEntry mod)=>Save(this,mod);

        internal BuildCost CostFor(string difficulty)=>Costs.FirstOrDefault(c=>c.Difficulty==(difficulty??""))?.Cost??Economy.Default(difficulty);
        internal void SetCost(string difficulty,BuildCost cost)
        {
            Costs.RemoveAll(c=>c.Difficulty==(difficulty??""));
            if(cost!=Economy.Default(difficulty))Costs.Add(new DifficultyCost{Difficulty=difficulty??"",Cost=cost});
        }
        internal float PriceOf(string id)=>Prices.FirstOrDefault(p=>p.Id==id)?.Price??Api.GetTerminal(id)?.Price??0;
        internal void SetPrice(string id,float price)
        {
            Prices.RemoveAll(p=>p.Id==id);
            if(price!=Api.GetTerminal(id)?.Price)Prices.Add(new TerminalPrice{Id=id,Price=price});
        }
    }

    // The page in the Unity Mod Manager window.
    internal static class SettingsPage
    {
        static readonly Dictionary<string,string> typing=new Dictionary<string,string>();
        static string note="",here;
        static bool prices,developer,data=true;

        // A number box that only takes effect while it holds a valid number.
        static float Number(string key,string label,float value,float min,float max,string unit)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label,GUILayout.Width(300));
            if(!typing.TryGetValue(key,out var text))text=value.ToString("0.##",CultureInfo.InvariantCulture);
            var now=GUILayout.TextField(text,GUILayout.Width(90));
            GUILayout.Label(unit,GUILayout.Width(180));
            GUILayout.FlexibleSpace(); GUILayout.EndHorizontal();
            if(now==text)return value;
            typing[key]=now;
            return float.TryParse(now,NumberStyles.Float,CultureInfo.InvariantCulture,out var v) && v>=min && v<=max?v:value;
        }
        static void Copy(string text,string what){ GUIUtility.systemCopyBuffer=text; note=what+" copied. Paste it with Ctrl+V."; }

        internal static void Draw(UnityModManager.ModEntry mod)
        {
            var s=Main.Settings;
            s.RadioBuilding=GUILayout.Toggle(s.RadioBuilding," Build service stops with the comms radio");
            if(s.RadioBuilding)
            {
                GUILayout.Label("Pick SERVICE STOPS on the radio. Aim at a track to build a stop there, or at a stop you built to change it.");
                s.EditExisting=GUILayout.Toggle(s.EditExisting," Stops that are already in the world can be edited too, and put back as they were");
                GUILayout.Space(4);
                if(GUILayout.Button((prices?"▼":"►")+" Prices",GUILayout.Width(160)))prices=!prices;
                if(prices)
                {
                    s.StopPrice=Number("stop","New stop (loco selector and cash register)",s.StopPrice,0,1e8f,"$, at normal cost");
                    foreach(var t in Api.TerminalDefs.ToList())
                    {
                        float was=s.PriceOf(t.Id),now=Number("t:"+t.Id,t.Name,was,0,1e8f,"$, at normal cost");
                        if(now!=was)s.SetPrice(t.Id,now);
                    }
                    s.RefundPercent=Number("refund","Money back when something is scrapped",s.RefundPercent,0,100,"% of what was paid");
                    if(GUILayout.Button("Reset prices",GUILayout.Width(160))){ s.Prices.Clear(); s.StopPrice=20000; s.RefundPercent=50; typing.Clear(); }
                }
                s.MaxPartDistance=Number("far","Parts can stand this far from the pit trigger",s.MaxPartDistance,5,200,"m (a diesel hose reaches about 6 m)");
                s.MinStopSpacing=Number("near","Keep stops this far apart",s.MinStopSpacing,3,200,"m");
                GUILayout.Space(4);
                if(GUILayout.Button((developer?"▼":"►")+" Developer controls",GUILayout.Width(160)))developer=!developer;
                if(developer)
                {
                    GUILayout.Label("Untick these to build where the radio would refuse. Stops added by mods are never refused.");
                    s.StraightOnly=GUILayout.Toggle(s.StraightOnly," Stops only on straight track, away from switches and track ends");
                    s.KeepClear=GUILayout.Toggle(s.KeepClear," Parts keep clear of tracks, buildings, other models and each other");
                }
            }
            GUILayout.Space(8);
            DebugPanel.OnGUI();
            GUILayout.Space(8);
            if(GUILayout.Button((data?"▼":"►")+" Data for modders",GUILayout.Width(160)))data=!data;
            if(!data)return;
            GUILayout.Label("Copies the exact data for a stop, to put in your mod's ServiceTerminals.json or its code.");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Where you are standing",GUILayout.Width(300));
            foreach(var code in new[]{false,true})
                if(GUILayout.Button(code?"Copy C#":"Copy JSON",GUILayout.Width(100)))
                {
                    var d=Export.Here(out here);
                    if(d!=null)Copy(code?Export.Code(d):Export.Json(d),"This spot");
                }
            if(here!=null)GUILayout.Label(here);
            GUILayout.FlexibleSpace(); GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Licenses, the game's and those from mods",GUILayout.Width(300));
            if(GUILayout.Button("Copy the list",GUILayout.Width(100)))
                try { Copy(string.Join("\n",Licenses.AllIds().Select(k=>k+"\t"+Licenses.NameOf(k)).ToArray()),"The license list"); } catch(Exception e){ note="Load a save first. "+e.Message; }
            GUILayout.FlexibleSpace(); GUILayout.EndHorizontal();
            foreach(var live in World.Live.Values.Where(l=>l.Root).ToList())
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label((live.Def.Name??live.Def.Id)+"  ("+live.Def.AllTerminals.Count()+" terminals"+(live.Def.PlayerBuilt?", yours":"")+")",GUILayout.Width(300));
                if(GUILayout.Button("Copy JSON",GUILayout.Width(100)))Copy(Export.Json(Export.Exact(live)),live.Def.Id);
                if(GUILayout.Button("Copy C#",GUILayout.Width(100)))Copy(Export.Code(Export.Exact(live)),live.Def.Id);
                GUILayout.FlexibleSpace(); GUILayout.EndHorizontal();
            }
            var mine=World.Live.Values.Where(l=>l.Root && l.Def.PlayerBuilt).ToList();
            if(mine.Count>0 && GUILayout.Button("Write all my stops to a file",GUILayout.Width(220)))
                try { note="Written to "+Export.Write(mod.Path,Export.Json(mine.Select(Export.Exact).ToArray())); } catch(Exception e){ note="Could not write the file: "+e.Message; }
            foreach(var d in Api.StopDefs.Where(d=>World.Status(d.Id)!="Built").ToList())GUILayout.Label(d.Id+": "+World.Status(d.Id));
            if(note!="")GUILayout.Label(note);
        }
    }
}
