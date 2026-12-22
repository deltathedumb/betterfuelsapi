using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityModManagerNet;

namespace BetterFuelsApi
{
    // Custom Car Loader integration. A CCL car mod is usually only an asset bundle, so it cannot call
    // the API. Instead it ships BetterFuels.json next to its ccl_bundle, and this loads it once CCL has
    // loaded the cars. Tanks, engines, burners and feeds without Liveries apply to every livery in that mod,
    // and a car id in Liveries stands for all of that car's liveries. CCL is never referenced directly,
    // so nothing here runs without it.
    internal static class CustomCars
    {
        internal const string FileName="BetterFuels.json";
        const string LoaderId="DVCustomCarLoader";
        static readonly HashSet<string> done=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<UnityModManager.ModEntry> pending=new Queue<UnityModManager.ModEntry>();
        static bool started;

        internal static bool Start()
        {
            if(started || UnityModManager.FindMod(LoaderId)==null) return false;
            started=true;
            // CCL loads a car mod's cars when UMM turns that mod on. Scanning a frame later lets CCL
            // finish whichever order the listeners run in.
            UnityModManager.toggleModsListen+=(m,on)=>{ if(on) pending.Enqueue(m); };
            foreach(var m in UnityModManager.modEntries) pending.Enqueue(m);
            return true;
        }

        internal static void Tick()
        {
            while(pending.Count>0)
            {
                var m=pending.Dequeue();
                if(m!=null && m.Active) Load(m);
            }
        }

        static void Load(UnityModManager.ModEntry m)
        {
            string file;
            try { file=Path.Combine(m.Path,FileName); if(!File.Exists(file)) return; }
            catch { return; }
            if(done.Contains(m.Info.Id)) return;
            var cars=Cars(m);
            if(cars.Count==0)
            {
                // CCL may not have loaded this mod yet. Leave it for the next toggle.
                if(Directory.EnumerateFiles(m.Path,"ccl_bundle",SearchOption.AllDirectories).Any())
                    Main.WarnOnce(m.Info.Id+": "+FileName+" found but Custom Car Loader loaded no cars from this mod.");
                return;
            }
            done.Add(m.Info.Id);
            try
            {
                Api.Install(Pack.Parse(Prepare(File.ReadAllText(file),cars)),m.Path);
                Main.Log("Loaded "+FileName+" from "+m.Info.Id+" for "+string.Join(", ",cars.Select(c=>c.Car)));
            }
            catch(Exception e) { Main.Error(m.Info.Id+": "+FileName+" was not loaded. "+e.Message); }
        }

        // CCL attaches a LoadedModSettings holding (car id, livery ids) to each car mod's settings GUI.
        internal static List<(string Car,List<string> Liveries)> Cars(UnityModManager.ModEntry m)
        {
            var cars=new List<(string,List<string>)>();
            foreach(var d in m.OnGUI?.GetInvocationList() ?? Array.Empty<Delegate>())
            {
                if(d.Target?.GetType().FullName!="CCL.Importer.LoadedModSettings") continue;
                if(!(Traverse.Create(d.Target).Field("Ids").GetValue() is IEnumerable ids)) continue;
                foreach(var o in ids)
                    if(o is ValueTuple<string,List<string>> t && t.Item1!=null && t.Item2!=null) cars.Add((t.Item1,t.Item2));
            }
            return cars;
        }

        // Fill in and expand Liveries before the pack is parsed and checked.
        internal static string Prepare(string json,IList<(string Car,List<string> Liveries)> cars)
        {
            var root=JObject.Parse(json);
            var all=cars.SelectMany(c=>c.Liveries).Distinct().ToArray();
            foreach(var section in new[]{"Tanks","Engines","Burners","Feeds"})
            {
                if(!(root[section] is JArray items)) continue;
                foreach(var item in items.OfType<JObject>())
                {
                    var given=(item["Liveries"] as JArray)?.Select(x=>(string)x).ToArray();
                    var used=given==null || given.Length==0 ? all
                        : given.SelectMany(id=>cars.Where(c=>c.Car==id).Select(c=>(IEnumerable<string>)c.Liveries)
                            .DefaultIfEmpty(new[]{id}).First()).Distinct().ToArray();
                    item["Liveries"]=new JArray(used);
                }
            }
            return root.ToString();
        }
    }
}
