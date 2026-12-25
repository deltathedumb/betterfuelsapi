using System;
using System.Linq;
using System.Runtime.CompilerServices;
using DV.Localization;
using DV.UI;
using DV.UI.PresetEditors;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // "Building service stops" on the game's difficulty screen, under the cost of summoning a work train. The choice is
    // only made there, and is kept in this mod's settings under the difficulty's name, so the game's own files are not touched.
    internal static class DifficultyRow
    {
        sealed class Row { internal SliderSelector Selector; internal bool Filling; }
        static readonly ConditionalWeakTable<DifficultyController,Row> rows=new ConditionalWeakTable<DifficultyController,Row>();

        [HarmonyPatch(typeof(DifficultyController),"Awake")]
        internal static class Create
        {
            static void Postfix(DifficultyController __instance)
            {
                try { Add(__instance); } catch(Exception e){ Main.WarnOnce("Difficulty screen: "+e.Message); }
            }
        }
        static void Add(DifficultyController screen)
        {
            var like=screen.summonWorkTrainMaxCostSliderSelector;
            if(!like || rows.TryGetValue(screen,out _))return;
            // The line of the list that holds this slider and its label, and nothing of another setting.
            var line=like.transform;
            while(line.parent && line.parent.GetComponentsInChildren<SliderSelector>(true).Length==1)line=line.parent;
            var copy=Object.Instantiate(line.gameObject,line.parent,false);
            copy.name="ServiceAPI building cost";
            copy.transform.SetSiblingIndex(line.GetSiblingIndex()+1);
            var selector=copy.GetComponentInChildren<SliderSelector>(true);
            // The game fills its label from a translation. This one has a fixed text.
            foreach(var l in copy.GetComponentsInChildren<Localize>(true))
            {
                var text=l.GetComponent<TMP_Text>();
                Object.DestroyImmediate(l);
                if(text)text.text="Building service stops";
            }
            var row=new Row{Selector=selector};
            rows.Add(screen,row);
            selector.SetValues(Economy.Names.ToList());
            selector.SelectionChanged+=(_,i)=>
            {
                if(row.Filling || screen.CurrentThing==null || i<0 || i>=Economy.Names.Length)return;
                Main.Settings.SetCost(screen.CurrentThing.Name,(BuildCost)i);
                Main.SaveSettings();
            };
            Fill(screen,row);
        }
        static void Fill(DifficultyController screen,Row row)
        {
            if(!row.Selector || screen.CurrentThing==null)return;
            row.Filling=true;
            try { row.Selector.SetSelectedIndex((int)Main.Settings.CostFor(screen.CurrentThing.Name),false); } finally { row.Filling=false; }
        }
        [HarmonyPatch(typeof(DifficultyController),"RefreshInterface")]
        internal static class Refresh
        {
            static void Postfix(DifficultyController __instance)
            {
                try { if(rows.TryGetValue(__instance,out var row))Fill(__instance,row); } catch(Exception e){ Main.WarnOnce("Difficulty screen: "+e.Message); }
            }
        }
        // The game's own presets are read-only on this screen, and so is this row for them.
        [HarmonyPatch(typeof(DifficultyController),"ToggleBunchOfElements")]
        internal static class Lock
        {
            static void Postfix(DifficultyController __instance,bool __0)
            {
                try { if(rows.TryGetValue(__instance,out var row) && row.Selector)row.Selector.ToggleInteractable(__0); } catch(Exception e){ Main.WarnOnce("Difficulty screen: "+e.Message); }
            }
        }
    }
}
