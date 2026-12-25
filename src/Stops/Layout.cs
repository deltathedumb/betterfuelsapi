using System;
using System.Collections.Generic;
using System.Linq;

namespace ServiceAPI
{
    // A place in the pit trigger's frame: metres right of the track, up and along it, and degrees clockwise.
    // Parts face where they are turned to. Plain numbers, so the layout can be checked without the game.
    public struct Place
    {
        public float X,Y,Z,Turn;
        public Place(float x,float y,float z,float turn){ X=x;Y=y;Z=z;Turn=turn; }
        float Rad=>Turn*(float)(Math.PI/180);
        // The point some metres to the right of this part, as a player facing it sees it.
        public Place Right(float metres)=>new Place(X-(float)Math.Cos(Rad)*metres,Y,Z+(float)Math.Sin(Rad)*metres,Turn);
        // Turn the whole place around the trigger.
        internal Place Around(float turn)
        {
            double a=turn*Math.PI/180,c=Math.Cos(a),s=Math.Sin(a);
            return new Place((float)(X*c+Z*s),Y,(float)(-X*s+Z*c),Norm(Turn+turn));
        }
        internal static float Norm(float a){ a%=360; return a<=-180?a+360:a>180?a-360:a; }
        public override string ToString()=>$"({X:0.00}, {Y:0.00}, {Z:0.00}) {Turn:0}°";
    }

    internal static class Layout
    {
        internal const float Lateral=3.24f;     // From the track centre to a row, as at the game's own stops.
        internal const float SelectorAlong=1f;  // The selector stands a little before the trigger.
        internal const float Gap=.002f;         // Between two cabinets in the game's rows.
        internal const float Bay=.342f;
        internal const float RegisterRight=-.65f;

        // Extent of a piece to the player's left (negative) and right of its own origin.
        internal delegate (float Lo,float Hi) Width(string piece);
        // Extra space between two neighbouring terminals, in bays.
        internal delegate float Space(string left,string right);

        // Where each terminal of a group stands, to the right of the first, and where the group ends.
        internal static float[] Row(IList<string> ids,Width width,Space space,out float lo,out float hi)
        {
            var at=new float[ids.Count];
            lo=0; hi=0;
            for(int i=0;i<ids.Count;i++)
            {
                var w=width(ids[i]);
                if(i==0){ lo=w.Lo; hi=w.Hi; continue; }
                at[i]=hi+Gap-w.Lo+space(ids[i-1],ids[i])*Bay;
                hi=at[i]+w.Hi;
            }
            return at;
        }

        // Sort terminals that stand somewhere into rows that this layout would space the same way, each with its first place.
        internal static List<(List<string> Ids,Place At)> Groups(List<(string Id,Place At)> found,Width width,Space space)
        {
            var rows=new List<(List<string> Ids,Place At)>();
            if(found.Count==0)return rows;
            var lead=found[0].At; var right=lead.Right(1);
            foreach(var (id,at) in found.OrderBy(f=>(f.At.X-lead.X)*(right.X-lead.X)+(f.At.Z-lead.Z)*(right.Z-lead.Z)))
            {
                int fits=rows.FindIndex(r=>
                {
                    var with=r.Ids.Concat(new[]{id}).ToList(); var to=r.At.Right(Row(with,width,space,out _,out _)[with.Count-1]);
                    return Math.Abs(to.X-at.X)<.02f && Math.Abs(to.Y-at.Y)<.02f && Math.Abs(to.Z-at.Z)<.02f && Math.Abs(Place.Norm(r.At.Turn-at.Turn))<1;
                });
                if(fits>=0)rows[fits].Ids.Add(id); else rows.Add((new List<string>{id},at));
            }
            return rows;
        }
        // Pumps across the track from the terminals and facing it, in the same order along it. For PumpRow.Across.
        internal static Place[] Across(IList<(float Lo,float Hi)> widths,bool left,float ground,float gap,float shift)
        {
            float side=left?-1:1;
            var line=new Place(-side*Lateral,ground,shift,Place.Norm(90*side)); var at=new Place[widths.Count];
            float x=(widths.Sum(w=>w.Hi-w.Lo)+gap*Math.Max(0,widths.Count-1))/2;
            for(int i=0;i<at.Length;i++){ at[i]=line.Right(x-widths[i].Hi); x-=widths[i].Hi-widths[i].Lo+gap; }
            return at;
        }
        // Where a tower may stand, best first: across the track from the cabinets with its spout over the trigger, then
        // further along on that side, then on the cabinets' side.
        internal static IEnumerable<Place> Stands(Place vanilla,bool left)
        {
            foreach(var side in new[]{left?0:180,left?180:0})
                for(int i=0;i<=40;i++)
                {
                    var at=vanilla.Around(side);
                    at.Z+=(i+1)/2*(i%2==0?-1:1);
                    yield return at;
                }
        }

        // Give every part a place. Moved parts keep theirs. The rest line up: charger box, register, selector, groups, pump.
        internal static Dictionary<PartDef,Place> Arrange(StopDef d,Width width,Func<string,TerminalDef> terminal,Func<string,Place> tower,Space space,float ground,
            Func<PartDef,Place,Dictionary<PartDef,Place>,bool> blocked=null,Func<PumpRow,List<Place[]>> pumpPlaces=null)
        {
            var places=new Dictionary<PartDef,Place>();
            float side=d.Left?-1:1;
            // Beside the track and facing it. The player's right is then towards -side along the track.
            var line=new Place(side*Lateral,ground,side*SelectorAlong,Place.Norm(-90*side));
            foreach(var p in d.Parts)if(!p.Automatic)places[p]=new Place(p.At[0],p.At[1],p.At[2],p.Turn);
            var selector=d.Parts.First(p=>p.Kind==PartDef.Selector);
            if(selector.Automatic)places[selector]=line;
            var from=places[selector];
            var register=d.Parts.First(p=>p.Kind==PartDef.Register);
            if(register.Automatic)places[register]=from.Right(RegisterRight);

            float end=width("selector").Hi,left=RegisterRight+width("register").Lo;
            Dictionary<PartDef,Place> But(PartDef host)=>places.Where(p=>p.Key!=host).ToDictionary(p=>p.Key,p=>p.Value);
            // The tank selector takes the first place to the right of the loco selector. If a group was put there by hand, it
            // goes left of the register or further right.
            var tanks=d.Parts.FirstOrDefault(p=>p.Kind==PartDef.Tanks && p.Automatic);
            if(tanks!=null)
            {
                var tries=Enumerable.Range(0,41).Select(i=>i==0?end+Gap-width("selector").Lo:i<=20?left-.05f-width("selector").Hi-(i-1)*Bay/2:end+Gap-width("selector").Lo+(i-20)*Bay).ToList();
                float at=blocked==null?tries[0]:tries.Where(x=>!blocked(tanks,from.Right(x),places)).DefaultIfEmpty(tries[0]).First();
                places[tanks]=from.Right(at);
                if(at==tries[0])end=at+width("selector").Hi; else if(at<0)left=at+width("selector").Lo;
            }
            string last=null;
            var ends=new Dictionary<PartDef,float>();   // Where a moved group ends, to the right of its own origin.
            foreach(var g in d.Parts.Where(p=>p.Kind==PartDef.Group))
            {
                Row(g.Terminals,width,space,out var lo,out var hi);
                if(!g.Automatic){ ends[g]=hi; continue; }
                float at=end+Gap-lo+(last!=null?space(last,g.Terminals[0])*Bay:0);
                places[g]=from.Right(at);
                end=at+hi; last=g.Terminals[g.Terminals.Count-1];
            }
            // Fuel pumps go to the first places of the layout with room for all of them. Without any, they stand beside the
            // terminals.
            if(pumpPlaces!=null)
            {
                var pumps=d.Parts.Where(p=>p.Kind==PartDef.Outlet && p.Automatic && terminal(p.For).Outlet==Components.DieselOutlet).ToList();
                var widths=pumps.Select(p=>width("outlet:"+p.For)).ToList();
                foreach(var at in pumpPlaces(new PumpRow(widths,d.Left,ground)))
                {
                    if(blocked!=null && pumps.Where((p,i)=>blocked(p,at[i],places)).Any())continue;
                    for(int i=0;i<pumps.Count;i++)places[pumps[i]]=at[i];
                    break;
                }
            }
            foreach(var o in d.Parts.Where(p=>p.Kind==PartDef.Outlet && p.Automatic && !places.ContainsKey(p)).OrderBy(p=>terminal(p.For).IsTower))
            {
                var t=terminal(o.For);
                if(t.IsTower)
                {
                    var stands=Stands(tower(o.Model==null?o.For:o.For+"@"+o.Model),d.Left);
                    places[o]=blocked==null?stands.First():stands.Where(x=>!blocked(o,x,places)).DefaultIfEmpty(stands.First()).First();
                    continue;
                }
                var w=width("outlet:"+o.For);
                var host=d.Parts.First(p=>p.Kind==PartDef.Group && p.Terminals.Contains(o.For));
                if(!host.Automatic && w.Hi<=0)places[o]=places[host].Right(width(host.Terminals[0]).Lo-.05f-w.Hi);
                else if(!host.Automatic)
                {
                    // Past whatever was put at the end of the group by hand, such as another fuel's outlet.
                    float at=ends[host]+.05f-w.Lo;
                    if(blocked!=null)for(int i=0;i<80 && blocked(o,places[host].Right(at),But(host));i++)at+=.05f;
                    places[o]=places[host].Right(at);
                    ends[host]=at+w.Hi;
                }
                else if(w.Hi<=0)   // The charger box stands to the left of its terminal, so it goes on the far left.
                {
                    float at=left-.05f-w.Hi;
                    places[o]=from.Right(at); left=at+w.Lo;
                }
                else
                {
                    float at=end+.05f-w.Lo;
                    places[o]=from.Right(at); end=at+w.Hi;
                }
            }
            return places;
        }
    }
}
