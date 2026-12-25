using System;
using System.Collections.Generic;
using System.Linq;
using DV.PointSet;
using DV.Utils;
using UnityEngine;

namespace ServiceAPI
{
    // A spot on a track. World positions here are the game's shifted ones; Absolute is the same everywhere.
    internal struct Spot
    {
        internal RailTrack Track;
        internal double Distance;
        internal Vector3 Position,Forward;
        internal float Away;    // Sideways from the track to the point that was asked about; right is positive.
        internal bool Valid=>Track;
        internal Vector3 Absolute=>Position-WorldMover.currentMove;
        internal Vector3 Right=>Vector3.Cross(Vector3.up,Forward).normalized;
        internal Quaternion Rotation=>Quaternion.LookRotation(Forward,Vector3.up);
    }
    internal static class Tracks
    {
        internal static RailTrack[] All
        {
            get { var r=SingletonBehaviour<RailTrackRegistryBase>.Instance; return r?r.AllTracks??Array.Empty<RailTrack>():Array.Empty<RailTrack>(); }
        }
        static EquiPointSet.Point[] Points(RailTrack t){ var set=t?t.GetKinkedPointSet():null; return set?.points; }
        static Vector3 World(EquiPointSet.Point p)=>(Vector3)p.position+WorldMover.currentMove;
        static Vector3 Flat(Vector3 v){ v.y=0; return v.sqrMagnitude<1e-6f?Vector3.forward:v.normalized; }

        // The point some metres along a track. Past the end gives the end.
        internal static Spot At(RailTrack t,double distance)
        {
            var points=Points(t);
            if(points==null || points.Length<2)return default;
            int i=0;
            while(i<points.Length-2 && points[i+1].span<distance)i++;
            double length=points[i+1].span-points[i].span;
            float k=length>0?Mathf.Clamp01((float)((distance-points[i].span)/length)):0;
            return new Spot{Track=t,Distance=points[i].span+length*k,Position=Vector3.Lerp(World(points[i]),World(points[i+1]),k),
                Forward=Flat(World(points[i+1])-World(points[i]))};
        }
        // The closest point on any of these tracks, measured level, within a range.
        internal static Spot Nearest(Vector3 to,float range,IEnumerable<RailTrack> tracks,float height=6)
        {
            var best=default(Spot);
            float bestSqr=range*range;
            foreach(var t in tracks)
            {
                var points=Points(t);
                if(points==null || points.Length<2)continue;
                for(int i=0;i<points.Length-1;i++)
                {
                    Vector3 a=World(points[i]);
                    // Points are close together, so most can be skipped on the first one alone.
                    float quick=(float)(points[i+1].span-points[i].span)+range+2;
                    if(Math.Abs(a.x-to.x)>quick || Math.Abs(a.z-to.z)>quick || Math.Abs(a.y-to.y)>height+quick)continue;
                    Vector3 b=World(points[i+1]),ab=b-a; ab.y=0;
                    var ap=to-a; ap.y=0;
                    float len=ab.sqrMagnitude,k=len>1e-8f?Mathf.Clamp01(Vector3.Dot(ap,ab)/len):0;
                    var p=Vector3.Lerp(a,b,k);
                    if(Math.Abs(p.y-to.y)>height)continue;
                    var off=to-p; off.y=0;
                    if(off.sqrMagnitude>=bestSqr)continue;
                    bestSqr=off.sqrMagnitude;
                    var forward=Flat(b-a);
                    best=new Spot{Track=t,Distance=points[i].span+(points[i+1].span-points[i].span)*k,Position=p,Forward=forward,
                        Away=Vector3.Dot(off,Vector3.Cross(Vector3.up,forward))};
                }
            }
            return best;
        }
        // The pieces of track around a point.
        internal static List<(Vector3 A,Vector3 B)> Around(Vector3 at,float range,IEnumerable<RailTrack> tracks)
        {
            var list=new List<(Vector3,Vector3)>();
            foreach(var t in tracks)
            {
                var points=Points(t);
                for(int i=0;points!=null && i<points.Length-1;i++)
                {
                    var a=World(points[i]);
                    if(Math.Abs(a.x-at.x)<range && Math.Abs(a.z-at.z)<range && Math.Abs(a.y-at.y)<20)list.Add((a,World(points[i+1])));
                }
            }
            return list;
        }
        internal static double Length(RailTrack t){ var p=Points(t); return p==null || p.Length==0?0:p[p.Length-1].span; }
        // Where a stop's trigger goes. The position settles which track is meant when several share a name.
        internal static Spot Find(StopDef d)
        {
            var all=All;
            var named=string.IsNullOrEmpty(d.Track)?new List<RailTrack>():all.Where(t=>t && t.name==d.Track).ToList();
            if(d.Position!=null)
            {
                var world=new Vector3(d.Position[0],d.Position[1],d.Position[2])+WorldMover.currentMove;
                var near=Nearest(world,5,named);
                if(!near.Valid)near=Nearest(world,5,all);
                if(near.Valid)return near;
            }
            return named.Count>0?At(named[0],d.Distance):default;
        }
    }
}
