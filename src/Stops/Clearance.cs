using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DV.CashRegister;
using DV.PointSet;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // A solid box: its centre, and half of each side as a vector.
    internal struct Block
    {
        internal Vector3 C,X,Y,Z;
        internal Block(Vector3 c,Vector3 x,Vector3 y,Vector3 z){ C=c;X=x;Y=y;Z=z; }
        internal float Rise=>Math.Abs(X.y)+Math.Abs(Y.y)+Math.Abs(Z.y);   // Half its height.
        internal Block Shifted(Vector3 by)=>new Block(C+by,X,Y,Z);
        internal Block In(Vector3 at,Quaternion turn)=>new Block(at+turn*C,turn*X,turn*Y,turn*Z);
        // From a part's own frame to the trigger's.
        internal Block At(Place p)
        {
            double a=p.Turn*Math.PI/180; float c=(float)Math.Cos(a),s=(float)Math.Sin(a);
            Vector3 R(Vector3 v)=>new Vector3(v.x*c+v.z*s,v.y,-v.x*s+v.z*c);
            return new Block(R(C)+new Vector3(p.X,p.Y,p.Z),R(X),R(Y),R(Z));
        }
        // Whether two boxes reach into each other by more than some metres.
        internal static bool Meet(Block a,Block b,float give)
        {
            var d=b.C-a.C;
            bool Apart(Vector3 axis,float scale)
            {
                float len=axis.magnitude;
                if(len<=scale*1e-3f)return false;
                axis/=len;
                float R(Block k)=>Math.Abs(Vector3.Dot(k.X,axis))+Math.Abs(Vector3.Dot(k.Y,axis))+Math.Abs(Vector3.Dot(k.Z,axis));
                return Math.Abs(Vector3.Dot(d,axis))>R(a)+R(b)-give;
            }
            var u=new[]{a.X,a.Y,a.Z}; var v=new[]{b.X,b.Y,b.Z};
            foreach(var x in u)if(Apart(x,0))return false;
            foreach(var x in v)if(Apart(x,0))return false;
            foreach(var x in u)foreach(var y in v)if(Apart(Vector3.Cross(x,y),x.magnitude*y.magnitude))return false;
            return true;
        }
    }

    // What is solid in each part, and whether it would stand in something.
    internal static class Clearance
    {
        internal const float Foot=.35f;         // Ground, paving and rails below this don't count.
        const float Cell=.5f;
        const float Give=.04f;                  // Parts may touch.
        static readonly Dictionary<string,List<Block>> pieces=new Dictionary<string,List<Block>>();
        static readonly Collider[] hits=new Collider[64];
        static int Mask=>LayerMask.GetMask("Default","Terrain");

        // ---- Shapes, from the colliders of the game's own pieces ----
        // The solid parts of a part, in its own frame.
        internal static List<Block> Of(PartDef p)
        {
            if(p.Kind==PartDef.Selector || p.Kind==PartDef.Tanks)return Piece("selector");
            if(p.Kind==PartDef.Register)return Piece("register");
            if(p.Kind==PartDef.Outlet)return Piece("outlet:"+p.For+(p.Model!=null?"@"+p.Model:""));
            var row=Layout.Row(p.Terminals,Builder.Width,Layouts.Space,out _,out _);
            return p.Terminals.SelectMany((id,i)=>Piece(id).Select(b=>b.Shifted(new Vector3(-row[i],0,0)))).ToList();
        }
        static List<Block> Piece(string key)
        {
            if(pieces.TryGetValue(key,out var known))return known;
            var list=new List<Block>(); var meshes=new List<MeshCollider>();
            var piece=Builder.Source(key,out var turn,out var without);
            if(piece)
                foreach(var c in piece.GetComponentsInChildren<Collider>(true))
                {
                    if(c.isTrigger || !c.enabled || (c.gameObject.layer!=0 && c.gameObject.layer!=11))continue;
                    if(without.Any(w=>w && c.transform.IsChildOf(w)) || c.GetComponentInParent<PluggableObject>())continue;
                    if(c is MeshCollider mesh){ if(mesh.sharedMesh)meshes.Add(mesh); continue; }
                    Vector3 centre,half;
                    if(c is BoxCollider box){ centre=box.center; half=box.size/2; }
                    else if(c is SphereCollider ball){ centre=ball.center; half=Vector3.one*ball.radius; }
                    else if(c is CapsuleCollider pill)
                    {
                        centre=pill.center; half=Vector3.one*pill.radius; half[pill.direction]=Mathf.Max(pill.radius,pill.height/2);
                    }
                    else continue;
                    Vector3 V(Vector3 v)=>turn*piece.InverseTransformVector(c.transform.TransformVector(v));
                    list.Add(new Block(turn*piece.InverseTransformPoint(c.transform.TransformPoint(centre)),
                        V(new Vector3(half.x,0,0)),V(new Vector3(0,half.y,0)),V(new Vector3(0,0,half.z))));
                }
            if(meshes.Count>0)
                try { list.AddRange(Cells(piece,meshes)); } catch(Exception e){ Main.WarnOnce("Shape of "+key+": "+e.Message); }
            return pieces[key]=list.SelectMany(AboveFoot).ToList();
        }
        // The part of a box that is higher than the ground it stands on.
        internal static IEnumerable<Block> AboveFoot(Block b)
        {
            float rise=b.Rise,top=b.C.y+rise,bottom=b.C.y-rise;
            if(top<Foot+.05f)yield break;
            if(bottom<Foot)
            {
                float half=(top-Foot)/2;
                bool Up(Vector3 v)=>Math.Abs(v.y)>.999f*v.magnitude && v.magnitude>0;
                if(Up(b.X) || Up(b.Y) || Up(b.Z))
                {
                    if(Up(b.X))b.X*=half/b.X.magnitude; else if(Up(b.Y))b.Y*=half/b.Y.magnitude; else b.Z*=half/b.Z.magnitude;
                    b.C.y=Foot+half;
                }
            }
            yield return b;
        }
        // The towers are one big mesh that can't be read, only touched. Feel it out far above the world, once.
        static List<Block> Cells(Transform piece,List<MeshCollider> meshes)
        {
            var probe=new GameObject("ServiceAPI probe");
            try
            {
                probe.transform.position=new Vector3(0,3000,0);
                var bounds=new Bounds(); bool first=true;
                foreach(var m in meshes)
                {
                    var copy=Object.Instantiate(m.gameObject,probe.transform,false);
                    copy.transform.localPosition=piece.InverseTransformPoint(m.transform.position);
                    copy.transform.localRotation=Quaternion.Inverse(piece.rotation)*m.transform.rotation;
                    copy.transform.localScale=m.transform.lossyScale;
                    copy.SetActive(true);
                }
                Physics.SyncTransforms();
                foreach(var c in probe.GetComponentsInChildren<MeshCollider>()){ if(first)bounds=c.bounds; else bounds.Encapsulate(c.bounds); first=false; }
                int size=1; float reach=Mathf.Max(bounds.size.x,Mathf.Max(bounds.size.y,bounds.size.z))/Cell+1;
                while(size<reach && size<256)size*=2;
                var cells=new HashSet<(int,int,int)>(); var origin=bounds.min-Vector3.one*.01f;
                bool Solid(Vector3 centre,float half)
                {
                    int n=Physics.OverlapBoxNonAlloc(centre,Vector3.one*half,hits,Quaternion.identity,~0,QueryTriggerInteraction.Ignore);
                    for(int i=0;i<n;i++)if(hits[i].transform.IsChildOf(probe.transform))return true;
                    return false;
                }
                void Fill(int x,int y,int z,int n)
                {
                    float half=n*Cell/2;
                    if(!Solid(origin+new Vector3(x*Cell+half,y*Cell+half,z*Cell+half),half))return;
                    if(n==1){ cells.Add((x,y,z)); return; }
                    n/=2;
                    for(int i=0;i<8;i++)Fill(x+(i&1)*n,y+(i>>1&1)*n,z+(i>>2&1)*n,n);
                }
                Fill(0,0,0,size);
                return Merge(cells,origin-probe.transform.position,Cell);
            }
            finally{ Object.DestroyImmediate(probe); }
        }
        // Fewer, bigger boxes for the same cells.
        internal static List<Block> Merge(HashSet<(int X,int Y,int Z)> cells,Vector3 origin,float cell)
        {
            var left=new HashSet<(int X,int Y,int Z)>(cells); var list=new List<Block>();
            foreach(var c in cells.OrderBy(c=>c.Y).ThenBy(c=>c.X).ThenBy(c=>c.Z))
            {
                if(!left.Contains(c))continue;
                int x=1,y=1,z=1;
                bool All(int x0,int x1,int y0,int y1,int z0,int z1)
                {
                    for(int i=x0;i<x1;i++)for(int j=y0;j<y1;j++)for(int k=z0;k<z1;k++)if(!left.Contains((c.X+i,c.Y+j,c.Z+k)))return false;
                    return true;
                }
                while(All(0,1,y,y+1,0,1))y++;
                while(All(0,1,0,y,z,z+1))z++;
                while(All(x,x+1,0,y,0,z))x++;
                for(int i=0;i<x;i++)for(int j=0;j<y;j++)for(int k=0;k<z;k++)left.Remove((c.X+i,c.Y+j,c.Z+k));
                var half=new Vector3(x,y,z)*(cell/2);
                list.Add(new Block(origin+new Vector3(c.X,c.Y,c.Z)*cell+half,new Vector3(half.x,0,0),new Vector3(0,half.y,0),new Vector3(0,0,half.z)));
            }
            return list;
        }

        // ---- Parts against each other ----
        internal static bool Clash(PartDef a,Place at,PartDef b,Place to)=>Clash(Of(a).Select(x=>x.At(at)).ToList(),Of(b).Select(x=>x.At(to)).ToList());
        internal static bool Clash(List<Block> a,List<Block> b)=>a.Any(x=>b.Any(y=>(x.C-y.C).sqrMagnitude<Sqr(Reach(x)+Reach(y)) && Block.Meet(x,y,Give)));
        static float Sqr(float v)=>v*v;
        static float Reach(Block b)=>b.X.magnitude+b.Y.magnitude+b.Z.magnitude;

        // ---- Parts against the world ----
        // Something solid that isn't ground, track, a vehicle or this stop itself. Boxes are in world space.
        internal static Collider InTheWay(IEnumerable<Block> blocks,LiveStop own,Transform ignore=null)
        {
            foreach(var b in blocks)
            {
                Vector3 half=new Vector3(b.X.magnitude,b.Y.magnitude,b.Z.magnitude)-Vector3.one*(Give/2);
                if(half.x<=0 || half.y<=0 || half.z<=0)half=Vector3.Max(half,Vector3.one*.005f);
                int n=Physics.OverlapBoxNonAlloc(b.C,half,hits,Quaternion.LookRotation(b.Z,b.Y),Mask,QueryTriggerInteraction.Ignore);
                for(int i=0;i<n;i++)
                {
                    var c=hits[i];
                    if(c is TerrainCollider || c.GetComponentInParent<TrainCar>() || c.GetComponentInParent<RailTrack>())continue;
                    if(ignore && c.transform.IsChildOf(ignore))continue;
                    var stop=c.GetComponentInParent<BuiltStop>();
                    if(stop && own!=null && stop.Live==own)continue;
                    return c;
                }
            }
            return null;
        }
        // Vehicles need this much room on each side of a track, up to a little above their roofs.
        const float Room=1.6f,TowerRoom=1.5f;
        internal static bool OnTrack(List<Block> blocks,List<(Vector3 A,Vector3 B)> track,bool tower)
        {
            float room=tower?TowerRoom:Room;
            foreach(var b in blocks)
            {
                float rise=b.Rise;
                List<Vector3> feet=null;
                foreach(var (a,z) in track)
                {
                    float rail=(a.y+z.y)/2;
                    if(b.C.y+rise<rail+.4f || b.C.y-rise>rail+4)continue;
                    float reach=Reach(b)+room+(z-a).magnitude;
                    if(Math.Abs(a.x-b.C.x)>reach || Math.Abs(a.z-b.C.z)>reach)continue;
                    foreach(var p in feet??(feet=Footprint(b)))if(Beside(p,a,z)<room)return true;
                }
            }
            return false;
        }
        // Points no more than 0.4 m apart all over a box, seen from above.
        static List<Vector3> Footprint(Block b)
        {
            var flat=new[]{b.X,b.Y,b.Z}.OrderByDescending(v=>v.x*v.x+v.z*v.z).Take(2).ToArray();
            var list=new List<Vector3>();
            int n=Math.Max(1,(int)Math.Ceiling(flat[0].magnitude/.2f)),m=Math.Max(1,(int)Math.Ceiling(flat[1].magnitude/.2f));
            for(int i=0;i<=n;i++)for(int j=0;j<=m;j++)list.Add(b.C+flat[0]*(2f*i/n-1)+flat[1]*(2f*j/m-1));
            return list;
        }
        static float Beside(Vector3 p,Vector3 a,Vector3 b)
        {
            float x=b.x-a.x,z=b.z-a.z,len=x*x+z*z,k=len>1e-8f?Mathf.Clamp01(((p.x-a.x)*x+(p.z-a.z)*z)/len):0;
            x=a.x+x*k-p.x; z=a.z+z*k-p.z;
            return (float)Math.Sqrt(x*x+z*z);
        }

        // The ground under a point, when it is no more than a step up or down.
        internal static float? Footing(Vector3 at)
        {
            foreach(var hit in Physics.RaycastAll(at+Vector3.up*.75f,Vector3.down,1.5f,Mask,QueryTriggerInteraction.Ignore).OrderBy(h=>h.distance))
                if(!hit.collider.GetComponentInParent<TrainCar>() && !hit.collider.GetComponentInParent<BuiltStop>())return hit.point.y;
            return null;
        }

        // ---- Straight track ----
        internal const float Straight=.75f;     // Degrees over the length of the plate and a little more: a radius of about 760 m.
        internal const float PlateHalf=2.55f;
        static readonly ConditionalWeakTable<RailTrack,EquiPointSet> smooth=new ConditionalWeakTable<RailTrack,EquiPointSet>();
        // How much a track turns around a spot, in degrees. Taken from its designed line, without the wear of old rails.
        internal static float Bend(Spot s)
        {
            if(!smooth.TryGetValue(s.Track,out var set))
            {
                var curve=s.Track.curve;
                if(!curve)return 0;
                set=EquiPointSet.FromBezierEquidistant(curve,curve.resolution,0,false,true);
                if(set?.points==null)return 0;
                smooth.Add(s.Track,set);
            }
            return Bend(set.points,s.Distance,5);
        }
        internal static float Bend(EquiPointSet.Point[] p,double at,double half)
        {
            if(p.Length<3)return 0;
            int Index(double d){ int lo=0,hi=p.Length-1; while(lo<hi){ int m=(lo+hi)/2; if(p[m].span<d)lo=m+1; else hi=m; } return lo; }
            float? first=null; float most=0;
            // The direction of each 2 m of it, against the first.
            for(double d=at-half;d<=at+half-1.99;d+=1)
            {
                int i=Index(d),j=Index(d+2);
                if(d<0 || j<=i || p[j].span-p[i].span<1)continue;
                var v=p[j].position-p[i].position;
                float a=(float)(Math.Atan2(v.x,v.z)*180/Math.PI);
                if(first==null)first=a; else most=Math.Max(most,Math.Abs(Place.Norm(a-first.Value)));
            }
            return most;
        }
    }
}
