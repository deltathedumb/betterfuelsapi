using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using ServiceAPI;
using UnityEngine;

// Everything that can be checked without the game: definitions, layout, prices and the data export.
static class Tests
{
    static int passed;
    static void Check(bool ok,string name){ if(!ok)throw new Exception("Failed: "+name); Console.WriteLine("PASS "+name); passed++; }
    static bool Near(double a,double b,double by=.002)=>Math.Abs(a-b)<by;
    static bool Invalid(Action a){ try { a(); return false; } catch(ArgumentException){ return true; } catch(JsonException){ return true; } }

    // Mesh extents measured from the game's files: cabinets, register, diesel pump and charger box.
    static (float,float) Width(string piece)=>piece=="outlet:diesel"?(.25f,1.11f):piece=="outlet:charger"?(-.80f,-.14f):piece=="register"?(-.31f,.31f):(-.17f,.17f);
    static Place Tower(string id)=>id=="coal"?new Place(0,.1f,0,0):new Place(4.04f,.1f,0,180);
    static StopDef Stop(string side,params string[] terminals)
    {
        var d=new StopDef{Id="t.stop",Track="track",Side=side,Terminals=terminals};
        d.Check(); d.Complete(Api.GetTerminal,Api.GetTerminalSet); return d;
    }
    static Layout.Space Between(float gap)=>(a,b)=>Api.GetTerminal(a).Section!=Api.GetTerminal(b).Section?gap:0;
    static Dictionary<PartDef,Place> Arrange(StopDef d,float gap=0)=>Layout.Arrange(d,Width,Api.GetTerminal,Tower,Between(gap),.2f);
    // A mod's layout: a space between sections, pumps across the track, terminals by resource.
    sealed class Grouped : StopLayout
    {
        internal float Gap=.5f,Apart=.6f; internal bool Pumps=true;
        public override float Space(TerminalDef left,TerminalDef right)=>left.Section!=right.Section?Gap:0;
        public override IEnumerable<Place[]> PlacePumps(PumpRow p){ if(Pumps)foreach(float shift in new[]{0f,1,-1,2,-2,3,-3,4,-4,5,-5,6,-6})yield return p.Across(Apart,shift); }
        public override void ArrangeRow(PitStopStation station,List<RowTerminal> row){ var x=row.OrderBy(t=>t.Added).ThenBy(t=>t.Resource).ToList(); row.Clear(); row.AddRange(x); row[1].SpaceBefore=Gap; }
    }
    // Every mistake a mod's layout could make.
    sealed class Broken : StopLayout
    {
        internal int How;
        public override float Space(TerminalDef left,TerminalDef right)=>How==0?-1:How==1?float.NaN:How==2?1e6f:throw new Exception("space");
        public override IEnumerable<Place[]> PlacePumps(PumpRow p)
        {
            if(How==0)return null;
            if(How==1)return new[]{new Place[p.Count+1]};
            if(How==2)return new[]{Enumerable.Repeat(new Place(float.NaN,0,0,0),p.Count).ToArray()};
            if(How==3)return new Place[][]{null};
            return Throws();
        }
        IEnumerable<Place[]> Throws(){ yield return null; throw new Exception("pumps"); }
        public override void ArrangeRow(PitStopStation station,List<RowTerminal> row)
        {
            row[0].SpaceBefore=1;
            if(How==0)row.RemoveAt(0); else if(How==1)row[0]=row[1]; else if(How==2)row[0]=null; else if(How==3)row[1].SpaceBefore=-1; else throw new Exception("row");
        }
    }
    static PartDef Part(StopDef d,string kind,string of=null)=>d.Parts.First(p=>p.Kind==kind && p.For==of);
    // Which way a part faces, as (right of track, along track).
    static (double,double) Facing(Place p)=>(Math.Sin(p.Turn*Math.PI/180),Math.Cos(p.Turn*Math.PI/180));

    static int Main()
    {
        try { Run(); Console.WriteLine(passed+" checks passed."); return 0; }
        catch(Exception e){ Console.WriteLine(e); return 1; }
    }
    static void Run()
    {
        Api.RegisterBuiltIn();
        Check(Api.TerminalDefs.Count()==10 && Api.TerminalSets.Count()==3,"ten terminals and three sets built in");

        // ---- Definitions ----
        var d=Stop("Right","repairs","diesel-service");
        Check(d.Terminals==null && d.AllTerminals.SequenceEqual(new[]{"electrical","mechanical","wheels","body","sand","oil","diesel"}),"sets open up in order");
        Check(d.Parts.Count(p=>p.Kind==PartDef.Selector)==1 && d.Parts.Count(p=>p.Kind==PartDef.Register)==1 && d.Parts.Count(p=>p.Kind==PartDef.Outlet)==1 && Part(d,PartDef.Outlet,"diesel")!=null,"selector, register and pump are added");
        d.Complete(Api.GetTerminal,Api.GetTerminalSet);
        Check(d.Parts.Count==4,"completing twice changes nothing");
        Check(Stop("Right").Parts.Count==2,"an empty stop is a selector and a register");
        d.Parts.First(p=>p.Kind==PartDef.Group).Terminals.Remove("diesel"); d.Complete(Api.GetTerminal,Api.GetTerminalSet);
        Check(d.Parts.All(p=>p.Kind!=PartDef.Outlet),"a pump goes with its terminal");
        Check(Invalid(()=>Stop("Right","oil","diesel-service")) && Invalid(()=>Stop("Right","nothing")),"two terminals for one resource, or an unknown one, refused");
        Check(Invalid(()=>Stop("Up","oil")) && Invalid(()=>new StopDef{Id="a b",Track="t"}.Check()) && Invalid(()=>new StopDef{Id="a"}.Check()) && Invalid(()=>new StopDef{Id="a",Track="t",Position=new[]{1f,2f}}.Check()),"bad stops refused");
        Check(Invalid(()=>Api.RegisterTerminal(new TerminalDef{Id="x.t",Name="X",Resource="Fule"})) && Invalid(()=>Api.RegisterTerminal(new TerminalDef{Id="oil",Name="X",Resource="Oil"})) && Invalid(()=>Api.RegisterTerminal(new TerminalDef{Id="x.t",Name="X",Resource="Oil",PriceMultiplier=0})),"bad terminals refused");
        Check(Invalid(()=>Api.RegisterTerminalSet(new TerminalSetDef{Id="x.g",Name="X",Terminals=new[]{"oil","none"}})) && Invalid(()=>Api.RegisterTerminalSet(new TerminalSetDef{Id="x.g",Name="X",Terminals=new[]{"oil","oil"}})),"bad sets refused");

        // ---- Layout, against the game's own stops ----
        d=Stop("Right","repairs","oil","sand","diesel");
        var at=Arrange(d); var selector=at[Part(d,PartDef.Selector)]; var group=d.Parts.First(p=>p.Kind==PartDef.Group);
        double Right(Place p)=>selector.Z-p.Z;   // On the right side of a track the player's right is back along it.
        Check(Near(selector.X,3.24) && Near(selector.Y,.2) && Near(Facing(selector).Item1,-1) && Near(Facing(selector).Item2,0),"a stop on the right faces the track");
        Check(Near(Right(at[Part(d,PartDef.Register)]),-.65),"the register is left of the selector");
        var row=Layout.Row(group.Terminals,Width,Layouts.Space,out _,out _);
        Check(row.Select((r,i)=>Near(Right(at[group].Right(r)),.342*(i+1))).All(x=>x),"terminals stand every 0.342 m, as in the game");
        Check(at.Values.All(p=>Near(p.X,3.24)),"everything is on one line");
        var pump=at[Part(d,PartDef.Outlet,"diesel")];
        Check(Right(pump)+.25>=Right(at[group].Right(row[6]))+.17 && Near(Right(pump)+.25,Right(at[group].Right(row[6]))+.17+.05),"the pump stands clear at the end");

        var left=Stop("Left","repairs","oil","sand","diesel"); var la=Arrange(left); var ls=la[Part(left,PartDef.Selector)];
        Check(Near(ls.X,-3.24) && Near(Facing(ls).Item1,1),"a stop on the left faces the track too");
        Check(la[left.Parts.First(p=>p.Kind==PartDef.Group)].Z>ls.Z && at[group].Z<selector.Z,"and its row runs the other way");

        d=Stop("Right","body","oil","charger"); at=Arrange(d,.5f); selector=at[Part(d,PartDef.Selector)]; group=d.Parts.First(p=>p.Kind==PartDef.Group);
        row=Layout.Row(group.Terminals,Width,Between(.5f),out _,out var end);
        Check(Near(row[1],.342*1.5) && Near(row[2],.342*2.5) && Near(end,.342*2.5+.17),"half a terminal of space between sections only");
        Check(selector.Z-at[Part(d,PartDef.Outlet,"charger")].Z-.14<-.65-.31,"the charger box goes left of the register");

        // ---- Components: a tank selector, and an outlet for each fuel ----
        Rules.TankSelectors=true;
        d=Stop("Right","repairs","oil","diesel"); at=Arrange(d); selector=at[Part(d,PartDef.Selector)]; group=d.Parts.First(p=>p.Kind==PartDef.Group);
        Check(d.Parts.Count(p=>p.Kind==PartDef.Tanks)==1 && Near(selector.Z-at[Part(d,PartDef.Tanks)].Z,.342) && Near(selector.Z-at[group].Z,.342*2),"the tank selector stands between the loco selector and the terminals");
        Check(Stop("Right","repairs","diesel").Parts.All(p=>p.Kind!=PartDef.Tanks),"only with an oil terminal");
        group.At=new[]{3.24f,.2f,selector.Z-.342f}; group.Turn=-90;
        bool NotThere(PartDef o,Place x,Dictionary<PartDef,Place> others)=>others.Any(k=>Math.Abs(k.Value.Z-x.Z)<(k.Key.Kind==PartDef.Register || k.Key.Kind==PartDef.Group?.45f:.33f));
        at=Layout.Arrange(d,Width,Api.GetTerminal,Tower,Between(0),.2f,NotThere);
        Check(at[Part(d,PartDef.Tanks)].Z-selector.Z>.65f+.31f+.17f,"left of the register when a group stands in its place");
        Rules.TankSelectors=false; d.Complete(Api.GetTerminal,Api.GetTerminalSet);
        Check(d.Parts.All(p=>p.Kind!=PartDef.Tanks),"and gone when no mod uses it");

        var oilDef=Api.GetTerminal("oil"); Check(!oilDef.HasOutlet && Api.GetTerminal("diesel").Outlet=="DieselOutlet" && Api.GetTerminal("charger").Outlet=="PowerOutlet" && Api.GetTerminal("coal").IsTower && !Api.GetTerminal("body").HasOutlet,"each terminal has the game's outlet to begin with");
        oilDef.Spout=Components.DieselOutlet; oilDef.Check();
        d=Stop("Right","oil","diesel"); (float,float) Pumps(string p)=>p=="outlet:oil"?Width("outlet:diesel"):Width(p);
        at=Layout.Arrange(d,Pumps,Api.GetTerminal,Tower,Between(0),.2f); selector=at[Part(d,PartDef.Selector)];
        double pumpA=selector.Z-at[Part(d,PartDef.Outlet,"oil")].Z,pumpB=selector.Z-at[Part(d,PartDef.Outlet,"diesel")].Z;
        Check(d.Parts.Count(p=>p.Kind==PartDef.Outlet)==2 && Near(pumpB-pumpA,1.11-.25+.05),"oil can have an outlet of its own, clear of diesel's");
        // A saved stop from before: the group and the diesel outlet have their places, oil's outlet is new.
        group=d.Parts.First(p=>p.Kind==PartDef.Group); var pumpD=Part(d,PartDef.Outlet,"diesel");
        group.At=new[]{3.24f,.2f,0}; group.Turn=-90; pumpD.At=new[]{3.24f,.2f,-.342f-.17f-.05f+.25f}; pumpD.Turn=-90;
        at=Layout.Arrange(d,Pumps,Api.GetTerminal,Tower,Between(0),.2f,(o,x,others)=>others.Any(k=>k.Key.Kind==PartDef.Outlet && Math.Abs(k.Value.Z-x.Z)<.86f));
        Check(at[pumpD].Z-at[Part(d,PartDef.Outlet,"oil")].Z>=.86f && at[pumpD].Z-at[Part(d,PartDef.Outlet,"oil")].Z<.95f,"a new outlet goes past one that was placed by hand");
        oilDef.Spout=null; d.Complete(Api.GetTerminal,Api.GetTerminalSet);
        Check(d.Parts.Count(p=>p.Kind==PartDef.Outlet)==1,"and goes when the terminal no longer has one");
        Check(Invalid(()=>new TerminalDef{Id="x.o",Name="X",Resource="Oil",Spout="CoalTower"}.Check()) && Invalid(()=>new TerminalDef{Id="x.o",Name="X",Resource="Oil",Spout="Bucket"}.Check()) && Invalid(()=>new TerminalDef{Id="x.o",Name="X",Resource="Fuel",Spout="PowerOutlet"}.Check()),"spouts that can't fill it refused");
        var old=new StopDef{Id="t.old",Track="t",Parts=new List<PartDef>{new PartDef{Kind="Selector"},new PartDef{Kind="Register"}}}; old.Check(); old.Complete(Api.GetTerminal,Api.GetTerminalSet);
        Check(old.Parts.Count==2 && old.Parts[0].Kind=="LocoSelector" && old.Parts[1].Kind=="CashRegister","stops saved by the first builds still load");

        d=Stop("Right","coal","water"); at=Arrange(d);
        Check(Near(at[Part(d,PartDef.Outlet,"water")].X,-4.04) && Near(at[Part(d,PartDef.Outlet,"water")].Z,0) && Near(at[Part(d,PartDef.Outlet,"coal")].X,0),"towers stand across the track from the cabinets");
        d=Stop("Left","water"); at=Arrange(d);
        Check(Near(at[Part(d,PartDef.Outlet,"water")].X,4.04),"on either side");

        // ---- Room ----
        Block B(float x,float y,float z,float w,float h,float l)=>new Block(new Vector3(x,y,z),new Vector3(w/2,0,0),new Vector3(0,h/2,0),new Vector3(0,0,l/2));
        var one=B(0,1,0,1,2,1);
        Check(Block.Meet(one,B(.9f,1,0,1,2,1),.04f) && !Block.Meet(one,B(1,1,0,1,2,1),.04f) && !Block.Meet(one,B(.98f,1,0,1,2,1),.04f) && !Block.Meet(one,B(0,3.1f,0,1,2,1),.04f),"boxes meet, touch and miss");
        var askew=B(0,1,0,1,2,1).At(new Place(1.15f,0,0,45));
        Check(Block.Meet(one,askew,.04f) && !Block.Meet(one,B(0,1,0,1,2,1).At(new Place(1.15f,0,1.15f,45)),.04f),"turned boxes too");
        var ahead=B(0,0,1,.1f,.1f,.1f).At(new Place(0,0,0,90));
        Check(Near(ahead.C.x,1) && Near(ahead.C.z,0) && Near(new Place(0,0,1,0).Around(90).X,1),"boxes turn the way parts do");
        var cut=Clearance.AboveFoot(B(0,1,0,.3f,2,.3f)).Single();
        Check(Near(cut.C.y-cut.Rise,Clearance.Foot) && Near(cut.C.y+cut.Rise,2) && !Clearance.AboveFoot(B(0,.1f,0,3,.4f,5)).Any(),"paving and rails underfoot don't count");
        var cells=new HashSet<(int X,int Y,int Z)>();
        for(int x=0;x<4;x++)for(int y=0;y<6;y++)for(int z=0;z<3;z++)if(x==0 || y==5)cells.Add((x,y,z));
        var merged=Clearance.Merge(cells,Vector3.zero,.5f);
        Check(merged.Count<=3 && Near(merged.Sum(b=>8*b.X.x*b.Y.y*b.Z.z),cells.Count*.125) && merged.All(a=>merged.All(b=>a.C==b.C || !Block.Meet(a,b,.01f))),"a tower's cells join up into a few boxes");

        var line=new List<(Vector3 A,Vector3 B)>(); for(int z=-20;z<20;z++)line.Add((new Vector3(0,0,z),new Vector3(0,0,z+1)));
        List<Block> Cabinet(float x,float z=0)=>new List<Block>{B(x,1.2f,z,.3f,1.7f,.32f)};
        Check(!Clearance.OnTrack(Cabinet(3.24f),line,false) && !Clearance.OnTrack(Cabinet(1.8f),line,false) && Clearance.OnTrack(Cabinet(1.7f),line,false) && Clearance.OnTrack(Cabinet(-.5f),line,false),"cabinets keep clear of vehicles");
        Check(!Clearance.OnTrack(new List<Block>{B(3.5f,3,0,3,5,8)},line,true) && Clearance.OnTrack(new List<Block>{B(0,2,0,14,3,.5f)},line,true) && !Clearance.OnTrack(new List<Block>{B(0,8,0,14,4,8)},line,true),"a tower may reach over a track, not stand on it");
        Check(Clearance.OnTrack(new List<Block>{B(0,2,5.5f,14,3,.5f)},line,true),"long walls across a track are found");

        // Two towers and a row, with the sizes of the game's own: each finds a free place of its own.
        var size=new Dictionary<string,Block>{{"water",B(0,3,0,2.6f,6,3)},{"coal",B(5.5f,5,-1.6f,6.8f,10,11)}};
        bool Taken(PartDef o,Place x,Dictionary<PartDef,Place> others)=>others.Any(k=>k.Key.Kind==PartDef.Outlet && Block.Meet(size[o.For].At(x),size[k.Key.For].At(k.Value),.04f)) || others.Any(k=>k.Key.Kind!=PartDef.Outlet && Block.Meet(size[o.For].At(x),B(0,1,0,.4f,2,.4f).At(k.Value),.04f));
        foreach(var side in new[]{"Right","Left"})
        {
            d=Stop(side,"repairs","water","coal");
            at=Layout.Arrange(d,Width,Api.GetTerminal,Tower,Between(0),.2f,Taken);
            var w=at[Part(d,PartDef.Outlet,"water")]; var k=at[Part(d,PartDef.Outlet,"coal")];
            float sign=side=="Right"?-1:1;
            Check(w.X*sign>0 && size["coal"].At(k).C.x*sign>0 && !Block.Meet(size["water"].At(w),size["coal"].At(k),.04f),"water and coal towers stand clear of each other and the cabinets, "+side.ToLowerInvariant());
        }
        var stands=Layout.Stands(new Place(4.04f,0,0,180),false).ToList();
        Check(stands.Take(5).Zip(new[]{0f,1,-1,2,-2},(x,z)=>Near(x.Z,z)).All(x=>x) && stands.Take(41).All(x=>x.X<0) && stands.Skip(41).All(x=>x.X>0),"towers try the nearest places first");

        // ---- Straight track ----
        DV.PointSet.EquiPointSet.Point[] Arc(double radius)=>Enumerable.Range(0,201).Select(n=>
        {
            double along=n*.5,a=along/radius;
            return new DV.PointSet.EquiPointSet.Point{span=along,position=new Vector3d(radius*(1-Math.Cos(a)),0,radius*Math.Sin(a))};
        }).ToArray();
        Check(Clearance.Bend(Arc(1e9),50,5)<.01f && Clearance.Bend(Arc(3000),50,5)<Clearance.Straight,"straight track, and track that only looks curved on paper");
        Check(new[]{100,200,300,500}.All(r=>Clearance.Bend(Arc(r),50,5)>Clearance.Straight),"curves are found");
        var bendAhead=Arc(1e9).Concat(Arc(150).Skip(1).Select(x=>{ x.position+=new Vector3d(0,0,100); x.span+=100; return x; })).ToArray();
        Check(Clearance.Bend(bendAhead,80,5)<.01f && Clearance.Bend(bendAhead,99,5)>Clearance.Straight && Clearance.Bend(Arc(1e9),1,5)<.01f,"only the track under the plate matters, and track ends are fine");
        Check(new StopSettings().StraightOnly && new StopSettings().KeepClear,"both rules are on until a developer turns them off");

        // ---- Parts placed by hand ----
        d=Stop("Right","diesel","charger"); group=d.Parts.First(p=>p.Kind==PartDef.Group);
        group.At=new[]{6f,.5f,10f}; group.Turn=180; at=Arrange(d);
        Check(at[group].X==6 && at[group].Z==10 && at[group].Turn==180 && Near(at[Part(d,PartDef.Selector)].X,3.24),"a moved group stays put and moves nothing else");
        pump=at[Part(d,PartDef.Outlet,"diesel")];
        Check(Near(pump.Z,10) && Near(pump.X-6,.342+.17+.05-.25),"its pump follows to its end");
        Part(d,PartDef.Outlet,"diesel").At=new[]{2.5f,0,-3f}; at=Arrange(d);
        Check(at[Part(d,PartDef.Outlet,"diesel")].Z==-3 && at[group].Z==10,"until the pump is moved too");
        Part(d,PartDef.Selector).At=new[]{5f,0,0}; Part(d,PartDef.Register).At=new[]{-5f,0,2f}; at=Arrange(d);
        Check(at[Part(d,PartDef.Selector)].X==5 && at[Part(d,PartDef.Register)].X==-5,"selector and register go anywhere");
        var turned=new Place(1,0,2,30).Around(90);
        Check(Near(turned.X,2) && Near(turned.Z,-1) && Near(turned.Turn,120) && Near(new Place(0,0,0,0).Right(2).X,-2),"turning places around the trigger");

        // ---- Prices ----
        var s=ServiceAPI.Main.Settings;
        Check(s.CostFor("Comfort")==BuildCost.Cheap && s.CostFor("Standard")==BuildCost.Normal && s.CostFor("Realistic")==BuildCost.Expensive && s.CostFor("My own")==BuildCost.Normal && s.CostFor(null)==BuildCost.Normal,"each difficulty has its cost");
        s.SetCost("Standard",BuildCost.Free); s.SetCost("My own",BuildCost.Off);
        Check(s.CostFor("Standard")==BuildCost.Free && s.CostFor("My own")==BuildCost.Off && s.Costs.Count==2,"and it can be changed");
        s.SetCost("Standard",BuildCost.Normal);
        Check(s.Costs.Count==1,"back to the default is not stored");
        Check(Economy.Terminal("diesel")==15000 && Economy.Terminals(new[]{"diesel","oil"})==22500 && Economy.NewStop==20000,"normal prices");
        s.SetPrice("diesel",9990); Check(Economy.Terminal("diesel")==10000 && Economy.Text(10000)=="$10,000" && Economy.Text(0)=="FREE","own prices, rounded to $50");
        s.SetPrice("diesel",15000); Check(s.Prices.Count==0,"default price is not stored");
        Check(Economy.Refund(15000)==7500 && Economy.Factor(BuildCost.Cheap)==.5f && Economy.Factor(BuildCost.Free)==0,"half the money back");
        Check(!Economy.Allowed,"building is off until it is switched on");
        s.RadioBuilding=true; Check(Economy.Allowed,"and on after"); s.RadioBuilding=false;

        // ---- Files and export ----
        var pack=StopPack.Parse(@"{""Terminals"":[{""Id"":""m.cheap"",""Name"":""CHEAP DIESEL"",""Resource"":""Fuel"",""Price"":5000,""PriceMultiplier"":0.8,""Label"":""CHEAP DIESEL""}],
            ""Sets"":[{""Id"":""m.set"",""Name"":""MY SET"",""Terminals"":[""oil"",""m.cheap""]}],
            ""Stops"":[{""Id"":""m.yard"",""Name"":""YARD"",""Track"":""[Y]_[HB]_[A-01-P]"",""Distance"":123.4,""Position"":[1,2,3],""Side"":""Left"",""Terminals"":[""m.set""]}]}");
        Api.Install(pack);
        var yard=Api.StopDefs.Single(x=>x.Id=="m.yard");
        Check(yard.AllTerminals.SequenceEqual(new[]{"oil","m.cheap"}) && Part(yard,PartDef.Outlet,"m.cheap")!=null && Api.GetStopStatus("m.yard")=="Waiting for a save","a mod's own terminals, sets and stops");
        Check(Invalid(()=>Api.Install(pack)) && Invalid(()=>StopPack.Parse("{\"Stpos\":[]}")) && Invalid(()=>Api.RegisterStops("{\"Terminals\":[{\"Id\":\"m.new\",\"Name\":\"N\",\"Resource\":\"Oil\"}],\"Stops\":[{\"Id\":\"m.bad\",\"Track\":\"t\",\"Terminals\":[\"missing\"]}]}")) && Api.GetTerminal("m.new")==null,"a bad file adds nothing");
        Check(Api.RemoveStop("m.yard") && !Api.RemoveStop("m.yard") && Api.GetStopStatus("m.yard")=="Unregistered","stops can be taken away");

        d=Stop("Left","repairs","diesel"); d.Name="A \"B\""; d.Distance=12.5; d.Position=new[]{1f,2f,3f};
        var places=Arrange(d); var exact=Export.Exact(d,default,p=>places[p]); exact.Distance=12.5;
        var again=StopPack.Parse(Export.Json(exact)).Stops.Single(); again.Complete(Api.GetTerminal,Api.GetTerminalSet); var pa=Arrange(again);
        Check(again.Parts.Count==d.Parts.Count && again.Parts.All(p=>p.At!=null) && again.Name==d.Name,"exported data reads back whole");
        Check(d.Parts.Zip(again.Parts,(x,y)=>Near(places[x].X,pa[y].X) && Near(places[x].Z,pa[y].Z) && Near(places[x].Turn,pa[y].Turn,.1) && x.Kind==y.Kind).All(x=>x),"and stands in exactly the same places");
        var code=Export.Code(exact);
        Check(code.Contains("Name = \"A \\\"B\\\"\"") && code.Contains("Kind = \"Outlet\", For = \"diesel\"") && code.Contains("Distance = 12.5") && code.Count(c=>c=='{')==code.Count(c=>c=='}'),"the C# export");
        

        Check(!Export.Json(exact).Contains("Plate") && !code.Contains("Plate") && exact.Plate=="Grate" && !Export.Json(exact).Contains("Replaces"),"the grate is there unless a stop says otherwise");
        var bare=exact.Copy(); bare.Plate="None"; bare.Replaces=new[]{1.5f,2,-3}; bare.Parts.Single(p=>p.Kind==PartDef.Outlet).Model="CoalServiceStation02";
        var bareAgain=StopPack.Parse(Export.Json(bare)).Stops[0];
        Check(bareAgain.Plate=="None" && bareAgain.Replaces.SequenceEqual(new[]{1.5f,2,-3}) && bareAgain.Copy().Parts.Any(p=>p.Model=="CoalServiceStation02") && Export.Code(bare).Contains("Plate = \"None\"") && Export.Code(bare).Contains("Replaces = new[] { 1.5f, 2f, -3f }") && Export.Code(bare).Contains("Model = \"CoalServiceStation02\""),
            "plate, tower model and the stop it replaces survive the export");
        Check(Invalid(()=>new StopDef{Id="a",Track="t",Plate="Gold"}.Check()) && Invalid(()=>new StopDef{Id="a",Track="t",Replaces=new[]{1f}}.Check()) && Invalid(()=>new StopDef{Id="a",Track="t",Parts=new List<PartDef>{new PartDef{Kind="Group",Model="x"}}}.Check()),"and are checked");

        // Reading a stop of the game's: rows stay where they stand, whatever a mod has moved.
        List<(string,Place)> Standing(Place at0,params (string,float)[] x)=>x.Select(t=>(t.Item1,at0.Right(t.Item2))).ToList();
        foreach(var turn in new[]{-90f,90,37})
        {
            var at0=new Place(3.24f,.12f,1,turn);
            var stock=Standing(at0,("electrical",.342f),("mechanical",.684f),("wheels",1.026f),("body",1.368f),("oil",1.71f),("sand",2.052f),("diesel",2.394f));
            // As BetterFuels lays it out: sand beside the repairs, then half a terminal of space.
            var better=Standing(at0,("electrical",.684f),("mechanical",1.026f),("wheels",1.368f),("body",1.71f),("sand",2.052f),("oil",2.565f),("diesel",2.907f));
            foreach(var stands2 in new[]{stock,better})
            {
                var rows=Layout.Groups(stands2,Width,Between(.5f));
                bool still=rows.All(g=>{ var to=Layout.Row(g.Ids,Width,Between(.5f),out _,out _); return g.Ids.Select((id,i)=>{ var x=g.At.Right(to[i]); var was=stands2.First(q=>q.Item1==id).Item2; return Near(x.X,was.X,.02) && Near(x.Z,was.Z,.02); }).All(x=>x); });
                Check(still && rows.Sum(g=>g.Ids.Count)==7 && rows[0].Ids.Count>=4,(stands2==stock?"the game's row":"BetterFuels' row")+" is read whole and stays put, turned "+turn);
                if(stands2==better)Check(rows.Count==1,"  as one group");
            }
        }
        Check(Layout.Groups(Standing(new Place(0,0,0,0),("oil",2),("sand",.342f),("body",0)),Width,Between(0)).Select(g=>string.Join(",",g.Ids)).SequenceEqual(new[]{"body,sand","oil"}),"spaces and order are kept");
        Check(Layout.Groups(new List<(string,Place)>{("oil",new Place(0,0,0,0)),("diesel",new Place(-.342f,0,0,90))},Width,Between(0)).Count==2 && Layout.Groups(new List<(string,Place)>(),Width,Between(0)).Count==0,"terminals that face elsewhere stand by themselves");
        Check(Existing.Kind("CoalServiceStation02 (1)")=="CoalServiceStation02" && Existing.Kind("WaterServiceStation01(Clone)")=="WaterServiceStation01" && Existing.Kind("X")=="X","tower names");
        var changed=JsonConvert.DeserializeObject<PlayerStop>(JsonConvert.SerializeObject(new PlayerStop{Stop=bare,Original=true,Untouched=true}));
        Check(changed.Original && !changed.Untouched && changed.Stop.Replaces!=null,"a changed stop is remembered as one of the game's");

        var mine=new PlayerStop{Stop=exact,Base=20000,Paid=new Dictionary<string,int>{{"diesel",15000}}};
        var text=JsonConvert.SerializeObject(mine); var back=JsonConvert.DeserializeObject<PlayerStop>(text);
        Check(back.Base==20000 && back.Paid["diesel"]==15000 && back.Stop.Parts.Count==exact.Parts.Count && back.Stop.Side=="Left","a player's stop survives the save");

        // ---- A knob beside the lever ----
        var two=StopPack.Parse(@"{""Terminals"":[{""Id"":""m.blend"",""Name"":""BLENDS"",""Resource"":""Fuel"",""PriceMultiplier"":0.5,
            ""Options"":[{""Id"":""summer"",""Name"":""SUMMER DIESEL""},{""Id"":""winter"",""Name"":""WINTER DIESEL"",""PriceMultiplier"":1.2}]}]}").Terminals.Single();
        var knob=new BuiltTerminal{Terminal=two,Option=two.Options[0]};
        Check(Prices.Label(knob)=="SUMMER DIESEL" && Near(Prices.Factor(knob),.5),"a terminal with options starts on the first");
        knob.Option=two.Options[1];
        Check(Prices.Label(knob)=="WINTER DIESEL" && Near(Prices.Factor(knob),.6),"each option has its name and price");
        Check(!knob.Choose(new TerminalOption{Id="other",Name="OTHER"},out var why) && why=="Unknown option" && !knob.Choose(two.Options[0],out why) && why=="Terminal not connected" && knob.Option==two.Options[1],"only the terminal's own options, and only while it stands");
        var plain=new BuiltTerminal{Terminal=Api.GetTerminal("diesel")};
        Check(Prices.Label(plain)==null && Prices.Factor(plain)==1 && !plain.Choose(two.Options[0],out _),"other terminals are as they were");
        TerminalDef Knob(string label,params (string,string,float)[] o)=>new TerminalDef{Id="x.k",Name="K",Resource="Fuel",Label=label,Options=o.Select(x=>new TerminalOption{Id=x.Item1,Name=x.Item2,PriceMultiplier=x.Item3}).ToArray()};
        Check(Invalid(()=>Knob(null,("a","A",1)).Check()) && Invalid(()=>Knob(null,("a","A",1),("a","B",1)).Check()) && Invalid(()=>Knob(null,("a","A",1),("b","",1)).Check())
            && Invalid(()=>Knob(null,("a","A",1),("b","B",0)).Check()) && Invalid(()=>Knob("L",("a","A",1),("b","B",1)).Check()),"bad options refused");
        Check(Invalid(()=>Api.AddKnob(null,null,x=>{})) && Api.GetKnob(null)==null,"no knob without a terminal");

        // ---- The layout: plain by itself, a mod's when it sets one ----
        oilDef.Spout=Components.DieselOutlet;
        Dictionary<PartDef,Place> Laid(StopDef of,Func<PartDef,Place,Dictionary<PartDef,Place>,bool> blocked=null)=>Layout.Arrange(of,Pumps,Api.GetTerminal,Tower,Layouts.Space,.2f,blocked,Layouts.Pumps);
        List<RowTerminal> Rowed()=>new[]{DV.ThingTypes.ResourceType.Car_DMG,DV.ThingTypes.ResourceType.Oil,DV.ThingTypes.ResourceType.Sand,DV.ThingTypes.ResourceType.Fuel}.Select((r,n)=>
        {
            var m=(LocoResourceModule)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(LocoResourceModule)); m.resourceType=r; return new RowTerminal(m,n==3);
        }).ToList();
        Check(Layouts.Plain && Api.StopLayout.GetType()==typeof(StopLayout),"nothing sets a layout but a mod");
        foreach(var side in new[]{"Right","Left"})
        {
            d=Stop(side,"repairs","sand","oil","diesel"); at=Laid(d); group=d.Parts.First(p=>p.Kind==PartDef.Group); float s1=side=="Right"?1:-1;
            row=Layout.Row(group.Terminals,Width,Layouts.Space,out _,out _);
            Check(row.Select((r,n)=>Near(r,.342*n)).All(x=>x) && at.Values.All(p=>Near(p.X,3.24*s1)),"without one, no space between groups and no pump across the track, "+side.ToLowerInvariant());
        }
        var plainRow=Rowed(); Check(Layouts.Row(null,plainRow).SequenceEqual(new[]{0,1,2,3}) && plainRow.All(t=>t.SpaceBefore==0) && Layouts.Pumps(new PumpRow(new[]{(.25f,1.11f)},false,0)).Count==0,"  and the game's rows keep their order");
        var grouped=new Grouped(); Api.StopLayout=grouped;
        var ordered=Rowed(); var expected=ordered.OrderBy(t=>t.Added).ThenBy(t=>t.Resource).Select(t=>ordered.IndexOf(t)).ToList();
        Check(!Layouts.Plain && Layouts.Row(null,ordered).SequenceEqual(expected) && !expected.SequenceEqual(new[]{0,1,2,3}) && ordered[expected[1]].SpaceBefore==.5f,"a mod's layout orders and spaces them");
        Check(Near(Layouts.Space("sand","oil"),.5) && Layouts.Space("oil","diesel")==0,"  and spaces built stops");
        foreach(var side in new[]{"Right","Left"})
        {
            d=Stop(side,"repairs","oil","diesel"); float s1=side=="Right"?1:-1;
            at=Laid(d); selector=at[Part(d,PartDef.Selector)];
            var po=at[Part(d,PartDef.Outlet,"oil")]; var pd=at[Part(d,PartDef.Outlet,"diesel")];
            Check(Near(po.X,-3.24*s1) && Near(pd.X,-3.24*s1) && Near(Facing(po).Item1,s1) && Near(Facing(selector).Item1,-s1),"pumps stand across the track and face it, "+side.ToLowerInvariant());
            // Each reaches 0.25 to 1.11 to its own right. Seen along the track that is where it really stands.
            (float Lo,float Hi) Span(Place p){ float a=p.Right(.25f).Z,b=p.Right(1.11f).Z; return (Math.Min(a,b),Math.Max(a,b)); }
            var so=Span(po); var sd=Span(pd);
            Check(Near(Math.Max(so.Lo,sd.Lo)-Math.Min(so.Hi,sd.Hi),.6) && Near((Math.Min(so.Lo,sd.Lo)+Math.Max(so.Hi,sd.Hi))/2,0),"  0.6 m apart and centred on the trigger");
            var oneGroup=at[d.Parts.First(p=>p.Kind==PartDef.Group)];
            Check(Math.Sign(so.Lo-sd.Lo)==Math.Sign(oneGroup.Z-oneGroup.Right(1).Z),"  in the order of their terminals");
        }
        d=Stop("Right","oil","diesel");
        at=Laid(d,(o,x,others)=>x.X<0 && x.Z>-3.5f);
        Check(at[Part(d,PartDef.Outlet,"oil")].X<0 && at[Part(d,PartDef.Outlet,"diesel")].X<0 && d.Parts.Where(p=>p.Kind==PartDef.Outlet).All(p=>at[p].Z<=-3.5f && at[p].Z>-7),"they slide along together to the nearest free place");
        at=Laid(d,(o,x,others)=>x.X<0);
        Check(d.Parts.Where(p=>p.Kind==PartDef.Outlet).All(p=>Near(at[p].X,3.24)),"and stay beside the terminals when there is none");
        grouped.Pumps=false; at=Laid(d);
        Check(d.Parts.Where(p=>p.Kind==PartDef.Outlet).All(p=>Near(at[p].X,3.24)),"or when the layout has no places for them");
        for(int how=0;how<5;how++)
        {
            Api.StopLayout=new Broken{How=how}; var kept=Rowed(); at=Laid(d);
            Check(Layouts.Space("sand","oil")==0 && d.Parts.Where(p=>p.Kind==PartDef.Outlet).All(p=>Near(at[p].X,3.24)) && Layouts.Row(null,kept).SequenceEqual(new[]{0,1,2,3}) && kept.All(t=>t.SpaceBefore==0),"a broken layout falls back to the plain one, "+(how+1)+" of 5");
        }
        Api.StopLayout=null; Check(Layouts.Plain,"and null goes back to it");
        oilDef.Spout=null;

        // ---- Licenses, with the names that installed locomotives use ----
        Check(new[]{"general:JNR D51","general:S2102-720","general:FEF-3","job:Hazmat1","custom:my.permit"}.All(Licenses.Valid),"license IDs from mods, spaces included");
        Check(new[]{null,"","general:","general: x","general:x ","D51","loco:D51"}.All(x=>!Licenses.Valid(x)),"anything else refused");
        bool permit=false; Api.RegisterLicense("oil permit",()=>permit,"Oil Permit");
        var rule=new LicenseRule{All=new[]{"custom:oil permit"},Any=new[]{"custom:a","custom:b"}};
        Check(rule.Missing(k=>false)=="custom:oil permit" && rule.Missing(k=>k=="custom:oil permit")=="custom:a / custom:b" && rule.Missing(k=>k!="custom:a")==null,"all of one list, any of the other");
        var locked=StopPack.Parse(@"{""Terminals"":[{""Id"":""m.locked"",""Name"":""LOCKED"",""Resource"":""Fuel"",""Licenses"":{""All"":[""custom:oil permit""]},
            ""Options"":[{""Id"":""a"",""Name"":""A""},{""Id"":""b"",""Name"":""B"",""Licenses"":{""Any"":[""general:JNR D51""]}}]}]}").Terminals.Single();
        var lockedBuilt=new BuiltTerminal{Terminal=locked,Option=locked.Options[0]};
        Check(lockedBuilt.MissingLicense=="custom:oil permit" && Licenses.Needs(lockedBuilt.MissingLicense)=="Needs Oil Permit","a terminal can need a license, and says which by name");
        permit=true; Check(lockedBuilt.MissingLicense==null,"and opens when it is bought");
        lockedBuilt.Option=locked.Options[1]; Check(lockedBuilt.MissingLicense=="general:JNR D51" && Licenses.NameOf("custom:gone")=="gone","options have licenses of their own");
        Check(Invalid(()=>Api.RegisterLicense("oil permit",()=>true)) && Invalid(()=>new TerminalDef{Id="x.l",Name="X",Resource="Oil",Licenses=new LicenseRule{All=new[]{"D51"}}}.Check()) && Invalid(()=>new StopDef{Id="a",Track="t",Licenses=new LicenseRule{Any=new[]{"general:"}}}.Check()),"bad rules refused");
        var gated=new StopDef{Id="t.gated",Track="t",Terminals=new[]{"oil"},Licenses=new LicenseRule{All=new[]{"general:JNR D51"}}}; gated.Check(); gated.Complete(Api.GetTerminal,Api.GetTerminalSet);
        Check(StopPack.Parse(Export.Json(gated)).Stops[0].Copy().Licenses.All.Single()=="general:JNR D51" && Export.Code(gated).Contains("All = new string[] { \"general:JNR D51\" }") && !Export.Json(d).Contains("Licenses"),"a stop's licenses survive the export");

        IconsAndMerge();

        // ---- Living with the game ----
        // The game collects every JsonConverter from every mod and saves with them. One of this mod's once crashed each save.
        var game=(IEnumerable<Type>)typeof(Newtonsoft.Json.UnityConverters.UnityConverterInitializer).GetMethod("FindCustomConverters",(System.Reflection.BindingFlags)62).Invoke(null,null);
        Check(game.All(t=>t.Assembly!=typeof(Api).Assembly) && typeof(Api).Assembly.GetTypes().All(t=>!typeof(JsonConverter).IsAssignableFrom(t)),"the game finds nothing of this mod to save with");
        var file=new System.Xml.Serialization.XmlSerializer(typeof(StopSettings)); var xml=new StringWriter();
        var mineSet=new StopSettings{RadioBuilding=true,StopPrice=12345}; mineSet.SetPrice("diesel",9000); mineSet.SetCost("My own",BuildCost.Free);
        file.Serialize(xml,mineSet); var readSet=(StopSettings)file.Deserialize(new StringReader(xml.ToString()));
        Check(readSet.RadioBuilding && readSet.StopPrice==12345 && readSet.PriceOf("diesel")==9000 && readSet.CostFor("My own")==BuildCost.Free,"the settings file can be written and read");
        var older=xml.ToString().Replace("<StopPrice>","<SectionGap>1.5</SectionGap><PumpsAcross>true</PumpsAcross><PumpGap>2</PumpGap><StopPrice>");
        readSet=(StopSettings)file.Deserialize(new StringReader(older));
        Check(older!=xml.ToString() && readSet.StopPrice==12345 && readSet.RadioBuilding && !typeof(StopSettings).GetFields().Any(f=>f.Name.Contains("Pump") || f.Name.Contains("Gap")),"and one from before the layout moved to mods still reads");
        Check(File.Exists(Sample) && StopPack.Parse(File.ReadAllText(Sample)).Stops.Length>0,"the example file is valid");
    }
    static void IconsAndMerge()
    {
        // ---- Icons ----
        Check(Icons.Game.Keys.OrderBy(x=>x).SequenceEqual(new[]{"body","charger","coal","diesel","electrical","mechanical","oil","sand","water","wheels"}) && Icons.Game.Keys.All(k=>Api.GetTerminal(k)!=null),"the game's icons go by the built-in terminals");
        TerminalDef Iconic(string icon,string option=null)=>new TerminalDef{Id="i.t",Name="I",Resource="Fuel",Icon=icon,Options=option==null?null:new[]{new TerminalOption{Id="a",Name="A"},new TerminalOption{Id="b",Name="B",Icon=option}}};
        foreach(var good in new[]{null,"water","icons/farm.png","Farm.JPG","mymod.farm"})Iconic(good,"coal").Check();
        Check(Invalid(()=>Iconic("a farm").Check()) && Invalid(()=>Iconic("").Check()) && Invalid(()=>Iconic("oil","no good").Check()) && Invalid(()=>Icons.CheckNew("diesel")) && Invalid(()=>Icons.CheckNew("a.png")),"icon names are checked");
        var here=Path.GetDirectoryName(Sample);
        Check(Rules.AssetPath(here,"icon.png")==Path.Combine(Path.GetFullPath(here),"icon.png") && File.Exists(Rules.AssetPath(here,"icon.png")) && Invalid(()=>Rules.AssetPath(here,"../secret.png")) && Invalid(()=>Rules.AssetPath(null,"icon.png")),"icon files stay in the mod's folder");
        LocoResourceModule Cabinet(DV.ThingTypes.ResourceType r){ var x=(LocoResourceModule)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(LocoResourceModule)); x.resourceType=r; return x; }
        var machine=Cabinet(DV.ThingTypes.ResourceType.Fuel);
        Check(Icons.Wanted(machine)==null && Icons.Wanted(Cabinet(DV.ThingTypes.ResourceType.Car_DMG))==null,"without one, terminals keep the game's");
        var fuelGroup=Api.GetGroup("dv.diesel"); fuelGroup.Icon="oil";
        Check(Icons.Wanted(machine)=="oil" && Icons.Wanted(Cabinet(DV.ThingTypes.ResourceType.Sand))==null,"a group's icon is on its terminals only");
        var optional=Iconic("icon.png","coal"); optional.Folder=here; optional.Check();
        var ours=new BuiltTerminal{Terminal=optional,Module=machine,Option=optional.Options[0]}; Icons.Watch(ours);
        Check(Icons.Wanted(machine)==Rules.AssetPath(here,"icon.png"),"a terminal's own comes before its group's");
        typeof(BuiltTerminal).GetProperty("Option").SetValue(ours,optional.Options[1]);
        Check(Icons.Wanted(machine)=="coal","and the knob option's before that");
        Api.RegisterFuel(new Fuel{Id="i.grade",Name="GRADE",Unit="L",Price=3,MJPerUnit=36,KgPerUnit=.8f,Icon="water"});
        var sold=new SharedTerminal(machine,null,"dv.diesel",null); SharedTerminal.Index.Add(machine,sold);
        Check(Icons.Wanted(machine)=="coal","standard fuel has none of its own");
        typeof(SharedTerminal).GetProperty("SelectedId").SetValue(sold,"i.grade");
        Check(Icons.Wanted(machine)=="water","the icon follows the grade on the knob");
        Api.GetFuel("i.grade").Change(f=>f.Icon="sand");
        Check(Icons.Wanted(machine)=="sand" && Invalid(()=>Api.GetFuel("i.grade").Change(f=>f.Icon="not one")) && Icons.Wanted(machine)=="sand","and changes with it");
        Check(Invalid(()=>Api.SetIcon(null,"oil")) && Invalid(()=>fuelGroup.Icon="not one") && fuelGroup.Icon=="oil","bad icons from code are refused"); fuelGroup.Icon=null;
        // The game's icon: 4 mm deep, 143 x 145 mm, facing -x.
        Icons.Shape(new Bounds(new Vector3(-.1513f,.0003f,1.9201f),new Vector3(.004f,.143f,.1448f)),out var corners,out var map,out var faces);
        Check(faces.Length==30 && corners.Length==20 && map.All(m=>m.x>=-1e-4 && m.x<=1.0001 && m.y>=-1e-4 && m.y<=1.0001) && map.Max(m=>m.x)>.999 && map.Max(m=>m.y)>.999,"the plate shows the whole picture");
        var centre=new Vector3(0,.0003f,1.9201f);
        Check(Enumerable.Range(0,10).All(i=>{ var a=corners[faces[i*3]]; var n=Vector3.Cross(corners[faces[i*3+1]]-a,corners[faces[i*3+2]]-a); return n.x<0 && Vector3.Dot(n,a-centre)>0; }),"every side of it faces out");
        Check(corners.Zip(map,(c,m)=>(c,m)).All(x=>Near(x.c.y,.0003-.0715+x.m.x*.143) && Near(x.c.z,1.9201-.0724+x.m.y*.1448)) && corners.Take(4).All(c=>Near(c.x,-.1533)),"the right way up, and not mirrored");
        var pixels=new[]{new Color32(10,20,30,255),new Color32(255,0,0,0),new Color32(0,0,0,128)};
        Check(Icons.OnPlate(pixels) && pixels[0].r==10 && pixels[1].r==200 && pixels[1].g==196 && pixels[2].r>90 && pixels[2].r<110 && pixels.All(x=>x.a==255) && !Icons.OnPlate(pixels),"clear parts of a picture show the plate");

        // ---- One mod in place of two ----
        Check(Api.GetStopStatus("nothing")=="Unregistered" && Api.GetStopStatus(null)=="Unregistered","one status for stops of either kind");
        var oldMod=(UnityModManagerNet.UnityModManager.ModEntry)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(UnityModManagerNet.UnityModManager.ModEntry));
        HarmonyLib.AccessTools.Field(oldMod.GetType(),"Info").SetValue(oldMod,new UnityModManagerNet.UnityModManager.ModInfo{Id="BetterFuelsApi"}); oldMod.Enabled=true;
        UnityModManagerNet.UnityModManager.modEntries.Add(oldMod);
        Check(!ServiceAPI.Main.Load(oldMod),"it won't run beside the mods it replaces"); UnityModManagerNet.UnityModManager.modEntries.Remove(oldMod);
    }
    static string Sample=>Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","..","..","..","SDK","ServiceTerminals.json");
}
