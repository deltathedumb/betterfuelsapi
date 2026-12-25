using System;
using System.Collections.Generic;
using System.Linq;
using DV.ThingTypes;
using UnityEngine;

namespace ServiceAPI
{
    // How terminals and fuel pumps line up, at the game's service points and at built stops. This one is plain: terminals
    // stand side by side in the order they come in, and pumps stand beside them. For anything else, derive from it,
    // override what you need and set Api.StopLayout. Its settings, if it has any, belong to your mod.
    // This mod does the moving. It checks that pumps have room, and a place in a part's At always comes first.
    public class StopLayout
    {
        // The terminals to the right of the car selector at one of the game's service points, from the player's left to
        // right. Put the list in the order you want and set SpaceBefore. Called once for each, when the player comes near.
        public virtual void ArrangeRow(PitStopStation station,List<RowTerminal> row){ }
        // Extra space between two neighbours at a built stop, in terminal widths. Keep to the same answer for the same two.
        public virtual float Space(TerminalDef left,TerminalDef right)=>0;
        // Where the fuel pumps go, best first: each is one place for every pump. The first with room for all of them is
        // used. With no places, or no room at any, the pumps stand beside their terminals.
        public virtual IEnumerable<Place[]> PlacePumps(PumpRow pumps)=>Enumerable.Empty<Place[]>();
    }

    // A terminal at one of the game's service points, while a StopLayout arranges it.
    public sealed class RowTerminal
    {
        public LocoResourceModule Terminal {get;}
        public ResourceType Resource=>Terminal.resourceType;
        // Added for a new fuel group, not one of the game's.
        public bool Added {get;}
        // Extra space to its left, in terminal widths.
        public float SpaceBefore;
        internal Transform Cabinet; internal float At;   // Metres right of the car selector, before it is moved.
        public RowTerminal(LocoResourceModule terminal,bool added){ Terminal=terminal; Added=added; }
    }

    // The fuel pumps of a stop, in the order of their terminals. Places are in the pit trigger's frame, see Place.
    public sealed class PumpRow
    {
        readonly IList<(float Left,float Right)> reach;
        public int Count=>reach.Count;
        // Whether the terminals stand left of the track, looking along it. Otherwise they stand right of it.
        public bool TerminalsLeft {get;}
        // Height of the row against the rails.
        public float Ground {get;}
        public PumpRow(IList<(float Left,float Right)> reach,bool terminalsLeft,float ground){ this.reach=reach; TerminalsLeft=terminalsLeft; Ground=ground; }
        // How far a pump reaches to the left (negative) and right of its place, as a player facing it sees it.
        public (float Left,float Right) Reach(int pump)=>reach[pump];
        // Places side by side across the track from the terminals and facing it, gap metres apart, with their middle
        // shift metres along the track from the pit trigger.
        public Place[] Across(float gap,float shift=0)=>Layout.Across(reach,TerminalsLeft,Ground,gap,shift);
    }

    public static partial class Api
    {
        static StopLayout layout=new StopLayout();
        // Set it from your mod's Load. The game's service points keep the layout they had when the player came near. Null
        // goes back to the plain one.
        public static StopLayout StopLayout { get=>layout; set{ layout=value??new StopLayout(); Main.StartUpdate(); } }
    }

    // Asks the layout. A mistake in a mod's layout is logged and the plain one takes over, so stops are always built.
    internal static class Layouts
    {
        const int Most=200;       // Places to try for pumps.
        const float Widest=20;    // Terminal widths.
        internal static bool Plain=>Api.StopLayout.GetType()==typeof(StopLayout);
        static bool Good(float space)=>Rules.NonNegative(space) && space<=Widest;
        static void Wrong(string what)=>Main.WarnOnce("StopLayout "+Api.StopLayout.GetType().FullName+": "+what);

        internal static float Space(string left,string right)
        {
            if(Plain)return 0;
            try
            {
                float v=Api.StopLayout.Space(Api.GetTerminal(left),Api.GetTerminal(right));
                if(Good(v))return v;
                Wrong("Space has to be 0 to "+Widest);
            }
            catch(Exception e){ Wrong(e.Message); }
            return 0;
        }
        internal static List<Place[]> Pumps(PumpRow pumps)
        {
            if(!Plain && pumps.Count>0)
                try
                {
                    var all=(Api.StopLayout.PlacePumps(pumps)??Enumerable.Empty<Place[]>()).Take(Most).ToList();
                    if(all.All(x=>x!=null && x.Length==pumps.Count && x.All(p=>Rules.Finite(p.X) && Rules.Finite(p.Y) && Rules.Finite(p.Z) && Rules.Finite(p.Turn))))return all;
                    Wrong("PlacePumps needs one place for every pump");
                }
                catch(Exception e){ Wrong(e.Message); }
            return new List<Place[]>();
        }
        // The order to stand in, as indexes into the row, with SpaceBefore set.
        internal static List<int> Row(PitStopStation station,List<RowTerminal> row)
        {
            if(!Plain && row.Count>0)
                try
                {
                    var list=row.ToList();
                    Api.StopLayout.ArrangeRow(station,list);
                    var order=list.Select(t=>row.IndexOf(t)).ToList();
                    if(order.Count==row.Count && order.Distinct().Count()==row.Count && !order.Contains(-1) && row.All(t=>Good(t.SpaceBefore)))return order;
                    Wrong("ArrangeRow has to keep every terminal in the list once, with SpaceBefore from 0 to "+Widest);
                }
                catch(Exception e){ Wrong(e.Message); }
            foreach(var t in row)t.SpaceBefore=0;
            return Enumerable.Range(0,row.Count).ToList();
        }
    }
}
