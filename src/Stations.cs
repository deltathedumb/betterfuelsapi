using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ServiceAPI
{
    // The service points that are switched on. Unity's own search goes through every object in the game, which is long
    // enough to see as a stutter when it is repeated, so it is done once and the rest are noted as the game wakes them.
    internal static class Stations
    {
        static readonly HashSet<PitStopStation> known=new HashSet<PitStopStation>();
        static bool searched;
        internal static List<PitStopStation> All()
        {
            // Those that were awake before this mod was loaded.
            if(!searched){ searched=true; known.UnionWith(Object.FindObjectsOfType<PitStopStation>()); }
            known.RemoveWhere(s=>!s);
            return known.Where(s=>s.gameObject.activeInHierarchy).ToList();
        }
        [HarmonyPatch(typeof(PitStopStation),"OnEnable")]
        internal static class Woke
        {
            [HarmonyPriority(Priority.First)]
            static void Prefix(PitStopStation __instance)=>known.Add(__instance);
        }
    }
}
