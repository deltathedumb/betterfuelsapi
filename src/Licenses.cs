using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DV;
using DV.Localization;
using DV.ThingTypes;
using DV.Utils;
using HarmonyLib;
using UnityEngine;

namespace ServiceAPI
{
    // Licenses needed for something: every one in All, and at least one in Any when it has entries.
    //   general:ID and job:ID are licenses the career manager sells: the game's own, and those that other mods add to the
    //   game, such as locomotive licenses from DV Custom Licenses. The ID is the license's Identifier and may have spaces.
    //   custom:ID is any test a mod registers with Api.RegisterLicense.
    public sealed class LicenseRule
    {
        public string[] All=Array.Empty<string>(),Any=Array.Empty<string>();
        public bool ShouldSerializeAll()=>All!=null && All.Length>0;
        public bool ShouldSerializeAny()=>Any!=null && Any.Length>0;
        // The first license that is missing, or null. With only Any left open, all its choices joined by " / ".
        public string Missing(Func<string,bool> has)
        {
            foreach(var key in All)if(!has(key))return key;
            return Any.Length!=0 && !Any.Any(has)?string.Join(" / ",Any):null;
        }
        internal void Check(string what="Licenses")
        {
            if(All==null)All=Array.Empty<string>(); if(Any==null)Any=Array.Empty<string>();
            foreach(var key in All.Concat(Any))
                if(!Licenses.Valid(key))throw new ArgumentException(what+": a license is general:ID, job:ID or custom:ID, not "+(key??"null"));
        }
        internal LicenseRule Copy()=>new LicenseRule{All=All.ToArray(),Any=Any.ToArray()};
    }

    internal static class Licenses
    {
        static readonly Dictionary<string,(Func<bool> Owned,string Name)> custom=new Dictionary<string,(Func<bool>,string)>(StringComparer.Ordinal);
        internal static bool Valid(string key)=>key!=null && Regex.IsMatch(key,@"^(general|job|custom):\S(.*\S)?\z");
        static string Id(string key)=>key.Substring(key.IndexOf(':')+1);
        internal static void Register(string id,Func<bool> owned,string name)
        {
            if(!Valid("custom:"+id))throw new ArgumentException("Invalid license ID "+(id??"null"));
            custom.Add(id,(owned??throw new ArgumentNullException(nameof(owned)),name));
        }
        // By ID first. The game's own can also go by their old enum name, such as Hazmat1.
        static GeneralLicenseType_v2 General(string id){ var all=Globals.G.Types.generalLicenses; return all.FirstOrDefault(l=>l && l.id==id)??all.FirstOrDefault(l=>l && l.v1.ToString()==id); }
        static JobLicenseType_v2 Job(string id){ var all=Globals.G.Types.jobLicenses; return all.FirstOrDefault(l=>l && l.id==id)??all.FirstOrDefault(l=>l && l.v1.ToString()==id); }

        internal static bool Has(string key)
        {
            if(!Valid(key))return false;
            try
            {
                var id=Id(key);
                if(key.StartsWith("custom:"))return custom.TryGetValue(id,out var c) && c.Owned();
                var manager=SingletonBehaviour<LicenseManager>.Instance;
                if(!manager)return false;
                bool general=key.StartsWith("general:");
                var g=general?General(id):null; var j=general?null:Job(id);
                if(g)return manager.IsGeneralLicenseAcquired(g);
                if(j)return manager.IsJobLicenseAcquired(j);
                Main.WarnOnce("There is no license "+key+". Is the mod that adds it installed? What needs it stays locked.");
            }
            catch(Exception e){ Main.WarnOnce("License "+key+": "+e.Message); }
            return false;
        }
        // What the player calls it.
        internal static string NameOf(string key)
        {
            if(key==null)return "";
            if(key.Contains(" / "))return string.Join(" / ",key.Split(new[]{" / "},StringSplitOptions.None).Select(NameOf));
            if(!Valid(key))return key;
            var id=Id(key);
            try
            {
                if(key.StartsWith("custom:"))return custom.TryGetValue(id,out var c)?c.Name??id:id;
                string text=key.StartsWith("general:")?General(id)?.localizationKey:Job(id)?.localizationKey;
                var name=string.IsNullOrEmpty(text)?null:LocalizationAPI.L(text);
                return string.IsNullOrWhiteSpace(name)?id:name;
            }
            catch{ return id; }
        }
        internal static string Needs(string key)=>"Needs "+NameOf(key);
        internal static IEnumerable<string> AllIds()
        {
            var t=Globals.G.Types;
            return t.generalLicenses.Where(l=>l).Select(l=>"general:"+l.id).Concat(t.jobLicenses.Where(l=>l).Select(l=>"job:"+l.id)).Concat(custom.Keys.Select(k=>"custom:"+k));
        }

        // ---- Locked terminals ----
        sealed class Lock { internal BuiltTerminal Of; internal string Missing; internal float Next; }
        static readonly ConditionalWeakTable<LocoResourceModule,Lock> locks=new ConditionalWeakTable<LocoResourceModule,Lock>();
        internal static string Missing(BuiltTerminal t)=>t.Stop?.Licenses?.Missing(Has)??t.Terminal.Licenses?.Missing(Has)??t.Option?.Licenses?.Missing(Has);
        internal static void Watch(BuiltTerminal t)
        {
            if(t.Stop.Licenses!=null || t.Terminal.Licenses!=null || t.Terminal.Options?.Any(o=>o.Licenses!=null)==true)locks.Add(t.Module,new Lock{Of=t});
        }
        internal static void Recheck(LocoResourceModule m){ if(locks.TryGetValue(m,out var l))l.Next=0; }
        // Looked up twice a second, so buying the license opens the terminal at once.
        static string Closed(LocoResourceModule m)
        {
            if(!locks.TryGetValue(m,out var l))return null;
            if(Time.time>=l.Next || l.Next>Time.time+1){ l.Next=Time.time+.5f; l.Missing=Missing(l.Of); }
            return l.Missing;
        }
        [HarmonyPatch(typeof(LocoResourceModule),"SetUnitsToBuy")]
        internal static class Order
        {
            // Taking an order back is always possible.
            static bool Prefix(LocoResourceModule __instance,float __0)=>__0<=__instance.UnitsToBuy || Closed(__instance)==null;
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateStatusText")]
        internal static class Screen
        {
            [HarmonyPriority(Priority.VeryLow)]
            static void Postfix(LocoResourceModule __instance)
            {
                var missing=Closed(__instance);
                if(missing==null)return;
                __instance.statusText.color=__instance.colHardError;
                __instance.statusText.text=Needs(missing).ToUpperInvariant();
            }
        }
    }
}
