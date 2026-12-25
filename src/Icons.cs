using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ServiceAPI
{
    // The icon on top of a terminal. Definitions name one in their Icon field:
    //   one of the game's own: body, wheels, mechanical, electrical, sand, oil, diesel, charger, water or coal,
    //   the path of a .png or .jpg in the mod's folder, or
    //   the ID of a picture registered with Api.RegisterIcon.
    // The first that is set wins: Api.SetIcon, a fixed stop's, the selected fuel's, the knob option's, the terminal's, the
    // fuel group's. With none, the terminal keeps the game's icon.
    public static partial class Api
    {
        // Make a picture available to Icon fields. Square, and best at 512 x 512. Registering an ID again replaces its picture.
        public static void RegisterIcon(string id,Texture2D picture)
        {
            Icons.CheckNew(id);
            Icons.Register(id,picture?picture:throw new ArgumentNullException(nameof(picture)));
        }
        // The same from a .png or .jpg file, by its full path.
        public static void RegisterIcon(string id,string file)
        {
            Icons.CheckNew(id);
            Icons.Register(id,Icons.Load(file));
        }
        // Give one terminal an icon from code, on a built stop or one of the game's: a game icon or a registered ID.
        // It stays until it is changed again, whatever is selected. Null goes back to what the definitions say.
        public static void SetIcon(LocoResourceModule terminal,string icon)
        {
            if(!terminal)throw new ArgumentNullException(nameof(terminal));
            if(Icons.IsPicture(icon))throw new ArgumentException("Register the picture with RegisterIcon first");
            Icons.Check(icon,"The terminal"); Icons.Set(terminal,icon);
        }
    }

    internal static class Icons
    {
        // The game's icon meshes, by the ID of the built-in terminal that has them. All cut from one texture.
        internal static readonly Dictionary<string,string> Game=new Dictionary<string,string>(StringComparer.Ordinal){
            {"body","RefillIconRepairBody"},{"wheels","RefillIconRepairWheels"},{"mechanical","RefillIconRepairMechPT"},{"electrical","RefillIconRepairElecPT"},
            {"sand","RefillIconSand"},{"oil","RefillIconOil"},{"diesel","RefillIconDiesel"},{"charger","RefillIconRepairElectricity"},{"water","RefillIconWater"},{"coal","RefillIconCoal"}};
        // The colour of the game's plate, seen through clear parts of a picture.
        static readonly Color32 plate=new Color32(200,196,188,255);

        sealed class Own { internal string Icon; }
        sealed class Shown { internal string Key; internal bool Found=true; }
        static readonly ConditionalWeakTable<LocoResourceModule,Own> set=new ConditionalWeakTable<LocoResourceModule,Own>();
        static readonly ConditionalWeakTable<LocoResourceModule,Shown> shown=new ConditionalWeakTable<LocoResourceModule,Shown>();
        static readonly ConditionalWeakTable<LocoResourceModule,BuiltTerminal> built=new ConditionalWeakTable<LocoResourceModule,BuiltTerminal>();
        static readonly HashSet<LocoResourceModule> seen=new HashSet<LocoResourceModule>();
        static readonly Dictionary<string,Texture2D> registered=new Dictionary<string,Texture2D>(StringComparer.Ordinal);
        static readonly Dictionary<string,Material> materials=new Dictionary<string,Material>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string,Mesh> meshes=new Dictionary<string,Mesh>(StringComparer.Ordinal);
        static Material sheet;
        static Mesh blank;
        static bool used,dirty;

        // ---- Definitions ----
        internal static bool IsPicture(string icon)=>icon!=null && (icon.EndsWith(".png",StringComparison.OrdinalIgnoreCase) || icon.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase) || icon.EndsWith(".jpeg",StringComparison.OrdinalIgnoreCase));
        internal static void Check(string icon,string what)
        {
            dirty=true;
            if(icon==null)return;
            if(IsPicture(icon)){ if(icon.Length>200)throw new ArgumentException(what+": the Icon path is too long"); }
            else if(!Game.ContainsKey(icon))
                try { Rules.Id(icon); } catch(ArgumentException){ throw new ArgumentException(what+": Icon must be one of "+string.Join(", ",Game.Keys)+", a .png or .jpg file, or the ID of a registered picture"); }
            used=true;
        }
        internal static void CheckNew(string id)
        {
            Rules.Id(id);
            if(Game.ContainsKey(id) || IsPicture(id))throw new ArgumentException("An icon can't be called "+id);
        }
        internal static void Register(string id,Texture2D picture)
        {
            registered[id]=picture; materials.Remove(id); used=dirty=true;
            foreach(var m in seen)if(m && shown.TryGetValue(m,out var s) && s.Key==id)shown.Remove(m);
        }
        internal static void Set(LocoResourceModule m,string icon)
        {
            set.Remove(m); if(icon!=null)set.Add(m,new Own{Icon=icon});
            Show(m);
        }
        internal static void Watch(BuiltTerminal t){ built.Remove(t.Module); built.Add(t.Module,t); }

        // ---- Which icon ----
        // A game icon, a registered ID or a full path. Null for the terminal's own.
        internal static string Wanted(LocoResourceModule m)
        {
            if(set.TryGetValue(m,out var own))return own.Icon;
            Binding.Modules.TryGetValue(m,out var fixedStop);
            if(fixedStop?.Definition.Icon!=null)return Key(fixedStop.Definition.Icon,fixedStop.Definition.Folder);
            var shared=Api.GetSharedTerminal(m);
            var fuel=shared!=null?Api.GetFuel(shared.SelectedId):fixedStop?.fuel;
            if(fuel?.Icon!=null)return Key(fuel.Icon,fuel.Folder);
            if(built.TryGetValue(m,out var b) && (b.Option?.Icon??b.Terminal.Icon) is string icon)return Key(icon,b.Terminal.Folder);
            var group=fuel?.GroupInfo??Api.GetGroup(shared?.Group??Rules.Stock.FirstOrDefault(x=>x.Value==m.resourceType).Key);
            return group?.Icon==null?null:Key(group.Icon,group.Folder);
        }
        static string Key(string icon,string folder)
        {
            if(!IsPicture(icon))return icon;
            try { return Rules.AssetPath(folder,icon); }
            catch(Exception e){ Main.WarnOnce("Icon "+icon+": "+e.Message); return null; }
        }

        // ---- Showing it ----
        // The price and label are set again after every change of vehicle, grade or option, so the icon follows them.
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateResourcePricePerUnit")]
        internal static class Follow
        {
            [HarmonyPriority(Priority.Last)]
            static void Postfix(LocoResourceModule __instance){ seen.Add(__instance); Show(__instance); }
        }
        internal static void Tick()
        {
            if(!dirty)return;
            dirty=false; if(!used)return;
            seen.RemoveWhere(m=>!m);
            foreach(var m in seen.ToList())Show(m);
        }
        internal static void Show(LocoResourceModule m)
        {
            if(!used)return;
            try
            {
                var key=Wanted(m);
                if(shown.TryGetValue(m,out var now)?now.Key==key && now.Found:key==null)return;
                var sign=m.transform.Find("model/icon");
                var filter=sign?sign.GetComponent<MeshFilter>():null; var face=sign?sign.GetComponent<MeshRenderer>():null;
                if(!filter || !face || !filter.sharedMesh)return;
                if(now==null)shown.Add(m,now=new Shown());
                if(!sheet && filter.sharedMesh.name.StartsWith("RefillIcon",StringComparison.Ordinal))sheet=face.sharedMaterial;
                bool again=now.Key==key; now.Key=key;
                now.Found=key==null || Put(key,filter,face);
                if(key!=null && now.Found)return;
                if(!now.Found && !again)Main.WarnOnce("There is no icon "+key+". The terminal keeps the game's.");
                // By resource, since a copy may have been made of a terminal with another icon.
                Put(Api.BuiltIn(m.resourceType)?.Id,filter,face);
            }
            catch(Exception e){ Main.WarnOnce("Icon: "+e.Message); }
        }
        static bool Put(string key,MeshFilter filter,MeshRenderer face)
        {
            if(key==null || !sheet)return false;
            if(Game.TryGetValue(key,out var name))
            {
                if(!meshes.TryGetValue(name,out var mesh) || !mesh)
                {
                    foreach(var x in Resources.FindObjectsOfTypeAll<Mesh>())if(x.name.StartsWith("RefillIcon",StringComparison.Ordinal))meshes[x.name]=x;
                    if(!meshes.TryGetValue(name,out mesh))return false;
                }
                filter.sharedMesh=mesh; face.sharedMaterial=sheet;
                return true;
            }
            if(!materials.TryGetValue(key,out var material) || !material)
            {
                if(!registered.TryGetValue(key,out var picture) || !picture)
                {
                    if(!IsPicture(key))return false;
                    try { picture=Load(key); } catch(Exception e){ Main.WarnOnce("Icon: "+e.Message); return false; }
                    registered[key]=picture;
                }
                materials[key]=material=new Material(sheet){name="ServiceAPI icon "+Path.GetFileNameWithoutExtension(key),mainTexture=picture,mainTextureScale=Vector2.one,mainTextureOffset=Vector2.zero};
            }
            if(!blank)blank=Plate(filter.sharedMesh.bounds);
            filter.sharedMesh=blank; face.sharedMaterial=material;
            return true;
        }

        // ---- Pictures ----
        internal static Texture2D Load(string path)
        {
            if(!IsPicture(path) || !File.Exists(path))throw new FileNotFoundException("There is no .png or .jpg file "+path);
            var picture=new Texture2D(2,2,TextureFormat.RGBA32,true){name=Path.GetFileNameWithoutExtension(path),wrapMode=TextureWrapMode.Clamp,anisoLevel=4};
            if(!ImageConversion.LoadImage(picture,File.ReadAllBytes(path)))throw new InvalidDataException("Not a picture: "+path);
            var pixels=picture.GetPixels32();
            if(OnPlate(pixels))picture.SetPixels32(pixels);
            picture.Apply(true,true);
            return picture;
        }
        // The game's icons are painted on a light grey plate. True when the picture had clear parts to fill in.
        internal static bool OnPlate(Color32[] pixels)
        {
            bool any=false;
            for(int i=0;i<pixels.Length;i++)
            {
                var p=pixels[i]; if(p.a==255)continue;
                byte Mix(byte over,byte under)=>(byte)((over*p.a+under*(255-p.a)+127)/255);
                pixels[i]=new Color32(Mix(p.r,plate.r),Mix(p.g,plate.g),Mix(p.b,plate.b),255); any=true;
            }
            return any;
        }

        // ---- The plate ----
        // The game's icon is a flat plate with a narrow bevel, facing -x with its right along +y and its top along +z. Its mesh
        // shows a corner of the shared texture, so a picture gets a plate of the same size that shows all of it.
        internal static void Shape(Bounds b,out Vector3[] at,out Vector2[] uv,out int[] triangles)
        {
            float bevel=(b.max.x-b.min.x);
            Vector3 Corner(int i,bool front)
            {
                bool right=i==2 || i==3,top=i==1 || i==2; float d=front?bevel:0;   // Clockwise from the bottom left.
                return new Vector3(front?b.min.x:b.max.x,right?b.max.y-d:b.min.y+d,top?b.max.z-d:b.min.z+d);
            }
            var points=new List<Vector3>();
            for(int i=0;i<4;i++)points.Add(Corner(i,true));
            for(int i=0;i<4;i++){ int n=(i+1)%4; points.Add(Corner(i,false)); points.Add(Corner(n,false)); points.Add(Corner(n,true)); points.Add(Corner(i,true)); }
            at=points.ToArray();
            uv=at.Select(p=>new Vector2((p.y-b.min.y)/(b.max.y-b.min.y),(p.z-b.min.z)/(b.max.z-b.min.z))).ToArray();
            triangles=Enumerable.Range(0,5).SelectMany(q=>new[]{0,1,2,0,2,3}.Select(k=>q*4+k)).ToArray();
        }
        static Mesh Plate(Bounds b)
        {
            Shape(b,out var at,out var uv,out var triangles);
            var mesh=new Mesh{name="ServiceAPI icon",vertices=at,uv=uv,triangles=triangles};
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }
    }
}
