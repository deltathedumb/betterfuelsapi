using System;
using System.Collections.Generic;
using System.Linq;
using DV.CashRegister;
using DV.ThingTypes;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ServiceAPI
{
    // The game's own service stops. To be edited, one is read into a StopDef, put out of sight and built again from that,
    // so it is moved, extended and saved like any other. The original is only parked, and can always come back.
    internal static class Existing
    {
        static readonly string[] kinds={"GeneralServiceStation","CoalServiceStation","WaterServiceStation"};
        // "CoalServiceStation02 (1)" is a CoalServiceStation02.
        internal static string Kind(string name)
        {
            int cut=name.IndexOfAny(new[]{' ','('});
            return cut<0?name:name.Substring(0,cut);
        }
        // The game's stop that something is part of, or null.
        internal static PitStopStation Of(Transform t)
        {
            for(;t;t=t.parent)
            {
                if(!kinds.Any(t.name.StartsWith))continue;
                if(t.GetComponentInParent<BuiltStop>())return null;
                foreach(Transform c in t)if(c.GetComponent<PitStopStation>() is PitStopStation s && s && s.pitstop && s.locoResourceModules)return s;
            }
            return null;
        }
        internal static string Yard(Vector3 at)
        {
            var near=StationController.allStations?.Where(x=>x && x.stationInfo!=null).OrderBy(x=>(x.transform.position-at).sqrMagnitude).FirstOrDefault();
            return near?near.stationInfo.YardID:"";
        }
        internal static string NameOf(PitStopStation s)
        {
            var root=s.transform.parent.name;
            return (Yard(s.transform.position)+(root.StartsWith("Coal")?" COAL TOWER":root.StartsWith("Water")?" WATER TOWER":" SERVICE STOP")).Trim();
        }
        // Its own terminals, without cabinets that other mods added. Those mods add them to the new stop themselves.
        internal static List<LocoResourceModule> Modules(PitStopStation s)=>s.locoResourceModules.resourceModules.Where(m=>
        {
            if(!m)return false;
            for(var t=m.transform;t && t!=s.transform.parent;t=t.parent)if(t.name.StartsWith("ServiceAPI.Fuels."))return false;
            return true;
        }).ToList();
        internal static bool InUse(PitStopStation s)=>Modules(s).Any(m=>
        {
            var plug=m.GetComponentInChildren<PluggableObject>(true);
            // The game's diesel and charging terminals have a plug. When it isn't there, someone took it along.
            return m.IsFlowing || m.GetTotalUnitsInBasket()>0 || (plug?plug.IsHeldInHand || (plug.Socket && plug.Socket.GetComponentInParent<TrainCar>()):m.resourceType==ResourceType.Fuel || m.resourceType==ResourceType.ElectricCharge);
        });

        // Everything about a stop as it stands now, in the trigger's frame.
        internal static StopDef Read(PitStopStation s,IEnumerable<RailTrack> tracks)
        {
            var root=s.transform.parent; var pit=s.pitstop.transform.position;
            var spot=Tracks.Nearest(pit,3,tracks);
            if(!spot.Valid)throw new InvalidOperationException("No track at this stop");
            var back=Quaternion.Inverse(spot.Rotation);
            Place At(Transform piece,Quaternion facing)
            {
                var p=back*(piece.position-spot.Position);
                return new Place(p.x,p.y,p.z,Place.Norm((back*piece.rotation*Quaternion.Inverse(facing)).eulerAngles.y));
            }
            PartDef Part(string kind,Place at)=>new PartDef{Kind=kind,At=new[]{at.X,at.Y,at.Z},Turn=at.Turn};
            var register=root.GetComponentInChildren<CashRegisterWithModules>(true);
            if(!register)throw new InvalidOperationException("This stop has no register of its own");
            var absolute=spot.Absolute; var original=pit-WorldMover.currentMove; var selector=At(Builder.SelectorOf(s),Builder.Facing);
            var d=new StopDef{Id=World.NewId(),Name=NameOf(s),Track=spot.Track.name,Distance=spot.Distance,Position=new[]{absolute.x,absolute.y,absolute.z},
                Side=selector.X<0?"Left":"Right",Ground=selector.Y,Replaces=new[]{original.x,original.y,original.z},PlayerBuilt=true};
            var plate=root.Cast<Transform>().FirstOrDefault(c=>c.name.StartsWith(Templates.PlateName));
            d.Plate=!plate?StopDef.NoPlate:plate.name.Contains("closed")?StopDef.Solid:StopDef.Grate;
            d.Parts=new List<PartDef>{Part(PartDef.Selector,selector),Part(PartDef.Register,At(register.transform,Builder.Facing))};

            var tanks=root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name=="ServiceAPI.TankSelector");
            if(tanks)d.Parts.Add(Part(PartDef.Tanks,At(tanks,Builder.Facing)));

            var found=Modules(s).Select(m=>(Module:m,Terminal:Api.BuiltIn(m.resourceType)??throw new InvalidOperationException("Unknown terminal "+m.resourceType))).ToList();
            foreach(var (ids,at) in Layout.Groups(found.Select(x=>(x.Terminal.Id,At(x.Module.transform,Builder.Facing))).ToList(),Builder.Width,Layouts.Space))
            {
                var g=Part(PartDef.Group,at); g.Terminals=ids; d.Parts.Add(g);
            }
            foreach(var (m,t) in found)
            {
                if(!t.HasOutlet)continue;
                var piece=t.IsTower?root:Builder.HoseOf(m);
                if(!piece)continue;
                var o=Part(PartDef.Outlet,At(piece,t.IsTower?Quaternion.identity:Builder.Facing));
                o.For=t.Id; if(t.IsTower)o.Model=Kind(root.name);
                d.Parts.Add(o);
            }
            d.Check(); d.Complete(Api.GetTerminal,Api.GetTerminalSet);
            return d;
        }

        // Where the layout puts the pumps of one of the game's stations: the position and rotation for each outlet, or null
        // when it has no places or none with room. Models are only loaded with the player near.
        internal static Pose[] PumpPlaces(PitStopStation s,int outlets,out bool wanted)
        {
            wanted=false;
            if(Layouts.Plain || outlets<1 || !Templates.Ready)return null;
            var spot=Tracks.Nearest(s.pitstop.transform.position,3,Tracks.All);
            if(!spot.Valid)return null;
            var back=Quaternion.Inverse(spot.Rotation); var selector=back*(Builder.SelectorOf(s).position-spot.Position);
            var widths=Enumerable.Repeat(Builder.Width("outlet:diesel"),outlets).ToList(); var shape=Clearance.Of(new PartDef{Kind=PartDef.Outlet,For="diesel"});
            var track=Tracks.Around(spot.Position,40,Tracks.All);
            foreach(var places in Layouts.Pumps(new PumpRow(widths,selector.x<0,selector.y)))
            {
                wanted=true; var at=places.ToArray();
                for(int i=0;i<at.Length;i++)
                    if(Clearance.Footing(spot.Position+spot.Rotation*new Vector3(at[i].X,at[i].Y,at[i].Z)) is float y)at[i].Y=y-spot.Position.y;
                if(at.Any(p=>{ var solid=shape.Select(b=>b.At(p).In(spot.Position,spot.Rotation)).ToList(); return Clearance.OnTrack(solid,track,false) || Clearance.InTheWay(solid,null,s.transform.parent); }))continue;
                return at.Select(p=>new Pose(spot.Position+spot.Rotation*new Vector3(p.X,p.Y,p.Z),spot.Rotation*Quaternion.Euler(0,p.Turn,0)*Builder.Facing)).ToArray();
            }
            return null;
        }

        // ---- Out of sight and back ----
        // The game switches yards off by distance and on again, so an original isn't switched off itself. It goes into a
        // holder that is.
        static readonly Dictionary<string,(Transform Root,Transform Home,GameObject Holder)> parked=new Dictionary<string,(Transform,Transform,GameObject)>(StringComparer.Ordinal);
        internal static void Park(StopDef d)
        {
            if(d.Replaces==null)return;
            if(parked.TryGetValue(d.Id,out var p)){ if(p.Root)return; parked.Remove(d.Id); }
            var at=new Vector3(d.Replaces[0],d.Replaces[1],d.Replaces[2])+WorldMover.currentMove;
            var s=Resources.FindObjectsOfTypeAll<PitStopStation>().Where(x=>x && x.gameObject.scene.IsValid() && x.pitstop && x.transform.parent &&
                    kinds.Any(x.transform.parent.name.StartsWith) && !parked.Values.Any(o=>o.Root==x.transform.parent) && x.GetComponentsInParent<BuiltStop>(true).Length==0)
                .OrderBy(x=>(x.pitstop.transform.position-at).sqrMagnitude).FirstOrDefault();
            if(!s || (s.pitstop.transform.position-at).sqrMagnitude>2.25f)throw new InvalidOperationException("The game's stop that this one replaces was not found");
            var root=s.transform.parent; var home=root.parent;
            var holder=new GameObject("ServiceAPI replaced "+root.name);
            holder.SetActive(false); holder.transform.SetParent(home,false);
            root.SetParent(holder.transform,true);
            parked[d.Id]=(root,home,holder);
        }
        internal static void Unpark(string id)
        {
            if(!parked.TryGetValue(id,out var p))return;
            parked.Remove(id); BringBack(p);
        }
        static void BringBack((Transform Root,Transform Home,GameObject Holder) p)
        {
            if(p.Root)p.Root.SetParent(p.Home,true);
            if(p.Holder)Object.Destroy(p.Holder);
        }
    }
}
