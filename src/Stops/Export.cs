using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ServiceAPI
{
    // The exact data for a stop, ready to paste into a mod.
    internal static class Export
    {
        static float R(float v)=>(float)Math.Round(v,3);
        // Every part gets its measured place, so the copy stands exactly where the original does.
        internal static StopDef Exact(StopDef d,Spot spot,Func<PartDef,Place> place)
        {
            var c=d.Copy();
            c.Track=spot.Track?spot.Track.name:d.Track; c.Distance=Math.Round(spot.Distance,3);
            c.Position=Numbers(spot.Absolute);
            for(int i=0;i<c.Parts.Count;i++)
            {
                var at=place(d.Parts[i]);
                c.Parts[i].At=new[]{R(at.X),R(at.Y),R(at.Z)}; c.Parts[i].Turn=(float)Math.Round(at.Turn,1);
            }
            return c;
        }
        static float[] Numbers(Vector3 v)=>new[]{R(v.x),R(v.y),R(v.z)};
        internal static StopDef Exact(LiveStop s)=>Exact(s.Def,s.Spot,p=>Builder.PlaceOf(s,s.Parts[p]));

        // The closest track point to the player, with an empty row on the player's side of it.
        internal static StopDef Here(out string about)
        {
            about=null;
            if(!World.Ready){ about="Load a save first."; return null; }
            var spot=Tracks.Nearest(PlayerManager.PlayerTransform.position,40,Tracks.All);
            if(!spot.Valid){ about="No track within 40 m."; return null; }
            about="Track "+spot.Track.name+", "+spot.Distance.ToString("0.0",CultureInfo.InvariantCulture)+" m along it, "+Math.Abs(spot.Away).ToString("0.0",CultureInfo.InvariantCulture)+" m "+(spot.Away<0?"left":"right")+" of it."+(Clearance.Bend(spot)>Clearance.Straight?" The track is curved here.":"");
            return new StopDef{Id="yourmod.stop",Name="YOUR STOP",Track=spot.Track.name,Distance=Math.Round(spot.Distance,3),Position=Numbers(spot.Absolute),
                Side=spot.Away<0?"Left":"Right",Terminals=new[]{"repairs","diesel-service"}};
        }

        // A whole ServiceTerminals.json. Terminals and groups a mod does not have yet are not needed: these use built-in IDs.
        // Never put a JsonConverter in this mod: the game finds every one in every mod and uses it for its own saves.
        internal static string Json(params StopDef[] stops)
        {
            var root=JObject.FromObject(new{Stops=stops},JsonSerializer.Create(new JsonSerializerSettings{NullValueHandling=NullValueHandling.Ignore}));
            var text=new StringWriter(CultureInfo.InvariantCulture);
            using(var w=new JsonTextWriter(text){Formatting=Formatting.Indented})Write(w,root);
            return text.ToString();
        }
        // Indented, but lists of plain numbers and names stay on one line.
        static void Write(JsonTextWriter w,JToken t)
        {
            if(t is JObject o)
            {
                w.WriteStartObject();
                foreach(var p in o.Properties()){ w.WritePropertyName(p.Name); Write(w,p.Value); }
                w.WriteEndObject();
            }
            else if(t is JArray a && a.Any(x=>x is JContainer)){ w.WriteStartArray(); foreach(var x in a)Write(w,x); w.WriteEndArray(); }
            else if(t is JArray flat)w.WriteRawValue("["+string.Join(", ",flat.Select(x=>x.ToString(Formatting.None)))+"]");
            else t.WriteTo(w);
        }

        internal static string Code(StopDef d)
        {
            string N(double v)=>v.ToString("0.###",CultureInfo.InvariantCulture);
            string F(float v)=>N(v)+"f";
            string S(string s)=>"\""+s.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
            string Names(IEnumerable<string> x)=>string.Join(", ",x.Select(S));
            var b=new StringBuilder("ServiceAPI.Api.RegisterStop(new ServiceAPI.StopDef {\n");
            b.Append("    Id = ").Append(S(d.Id));
            if(d.Name!=null)b.Append(", Name = ").Append(S(d.Name));
            b.Append(",\n    Track = ").Append(S(d.Track)).Append(", Distance = ").Append(N(d.Distance));
            if(d.Position!=null)b.Append(", Position = new[] { ").Append(string.Join(", ",d.Position.Select(F))).Append(" }");
            b.Append(", Side = ").Append(S(d.Side)).Append(",\n");
            if(d.Plate!=StopDef.Grate)b.Append("    Plate = ").Append(S(d.Plate)).Append(",\n");
            if(d.Licenses!=null)
            {
                string L(string[] x)=>"new string[] { "+Names(x)+" }";
                b.Append("    Licenses = new ServiceAPI.LicenseRule { All = ").Append(L(d.Licenses.All)).Append(", Any = ").Append(L(d.Licenses.Any)).Append(" },\n");
            }
            if(d.Replaces!=null)b.Append("    Replaces = new[] { ").Append(string.Join(", ",d.Replaces.Select(F))).Append(" },\n");
            if(d.Terminals!=null)b.Append("    Terminals = new[] { ").Append(Names(d.Terminals)).Append(" }\n");
            if(d.Parts!=null)
            {
                b.Append("    Parts = new System.Collections.Generic.List<ServiceAPI.PartDef> {\n");
                foreach(var p in d.Parts)
                {
                    b.Append("        new ServiceAPI.PartDef { Kind = ").Append(S(p.Kind));
                    if(p.Terminals!=null)b.Append(", Terminals = new System.Collections.Generic.List<string> { ").Append(Names(p.Terminals)).Append(" }");
                    if(p.For!=null)b.Append(", For = ").Append(S(p.For));
                    if(p.Model!=null)b.Append(", Model = ").Append(S(p.Model));
                    if(p.At!=null)b.Append(", At = new[] { ").Append(string.Join(", ",p.At.Select(F))).Append(" }, Turn = ").Append(F(p.Turn));
                    b.Append(" },\n");
                }
                b.Append("    }\n");
            }
            return b.Append("});\n").ToString();
        }
        internal static string Write(string folder,string text)
        {
            var dir=Path.Combine(folder,"Exports"); Directory.CreateDirectory(dir);
            var file=Path.Combine(dir,"ServiceTerminals.json");
            File.WriteAllText(file,text);
            return file;
        }
    }
}
