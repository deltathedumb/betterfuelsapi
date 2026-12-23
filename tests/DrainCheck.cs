using System;
using System.Collections.Generic;
using System.Reflection;
using BetterFuelsApi;
using DV.CashRegister;
using DV.PitStops;
using DV.ThingTypes;
using HarmonyLib;
using LocoSim.Definitions;
using LocoSim.Implementations;
using LocoSim.Resources;

// Runs the terminal lever frame by frame against real containers: fill, reverse through zero, drain, stop, empty.
static class DrainCheck
{
    static T Blank<T>()=>(T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
    static void Put(object o,string field,object value)=>AccessTools.Field(o.GetType(),field).SetValue(o,value);
    static bool Near(double a,double b)=>Math.Abs(a-b)<.01;

    static LocoResourceModule m;
    static PitStopStation station;
    static ResourceContainer tank;
    static float clock;
    // What the game does with the lever, then what the API adds. A tenth of a second at the game's 15% a second.
    static void Frame(int flow)
    {
        clock+=.1f;
        Put(m,"locoParamData",new LocoParameterData(tank.amountReadOut.Value,100));
        m.Data.unitsToBuy=Math.Max(m.BuyMinLimit,Math.Min(m.BuyMaxLimit,m.Data.unitsToBuy+flow*1.5f));
        Draining.Step(m,station,flow,.1f,clock);
    }
    static void Frames(int flow,int n){ for(int i=0;i<n;i++)Frame(flow); }

    internal static void Test(Harmony h,Action<bool,string> check)
    {
        Draining.Options=new DrainOptions();
        foreach(var type in new[]{ResourceType.Fuel,ResourceType.Oil,ResourceType.Water})
        {
            var kind=type==ResourceType.Fuel?ResourceContainerType.FUEL:type==ResourceType.Oil?ResourceContainerType.OIL:ResourceContainerType.WATER;
            PortDefinition Port(string id,PortType io=PortType.READONLY_OUT)=>new PortDefinition(io,PortValueType.FUEL,id);
            tank=new ResourceContainer("tank",kind,50,100,Port("IN",PortType.EXTERNAL_IN),Port("USE",PortType.EXTERNAL_IN),Port("AMT"),Port("LEVEL"),Port("CAP"));
            var pit=Blank<PitStop>(); station=Blank<PitStopStation>(); station.pitstop=pit;
            var car=Blank<TrainCar>(); var parameters=Blank<SimulatedCarPitStopParameters>();
            Put(parameters,"resourceContainers",new List<ResourceContainer>{tank});
            Put(pit,"carList",new List<TrainCar>{car});
            Put(pit,"paramsList",new List<CarPitStopParametersBase>{parameters});
            Put(pit,"pitStopOccupied",true);
            m=Blank<LocoResourceModule>(); m.resourceType=type;
            var row=new CashRegisterModule.CashRegisterModuleData{car=car,pricePerUnit=3,resourceName="STOCK"};
            Put(m,"resourceData",new List<CashRegisterModule.CashRegisterModuleData>{row});
            Put(m,"pitStopStation",station);
            float Held()=>tank.amountReadOut.Value;
            string n=type.ToString().ToLowerInvariant();

            Frames(1,4);
            check(Near(row.unitsToBuy,6) && !Draining.Active(m) && Near(Held(),50),"lever fills as usual "+n);
            Frames(-1,7);
            check(row.unitsToBuy==0 && !Draining.Active(m) && Near(Held(),50),"reversing takes back the fill and pauses at zero "+n);
            Frames(-1,10);
            if(type==ResourceType.Water)
            {
                check(!Draining.Active(m) && Near(Held(),50),"water still stops at zero");
                Api.GetGroup("dv.water").Drainable=true; Frames(-1,2);
                check(Held()<50,"until its group is made drainable"); Api.GetGroup("dv.water").Drainable=false; Frame(0);
                continue;
            }
            float held=Held();
            check(Draining.Active(m) && held<50 && held>30 && Near(Draining.Total(m),50-held),"holding on empties the tank live "+n);
            check(row.unitsToBuy==0 && row.pricePerUnit==3 && row.resourceName=="STOCK","and never touches the order "+n);
            Frames(0,5);
            check(!Draining.Active(m) && Near(Held(),held),"letting go stops it "+n);
            Frames(1,4);
            check(Near(row.unitsToBuy,6) && Near(Held(),held),"forward fills again "+n);
            row.unitsToBuy=0; Frame(0); clock+=5; Frames(-1,1);
            check(Near(Held(),held-1.5),"from neutral it starts at once, at the game's own rate "+n);
            Frame(0); Draining.Options=new DrainOptions{RatePerSecond=.3f}; Frames(-1,1);
            check(Near(Held(),held-4.5),"the rate can be changed "+n);
            Draining.Options=new DrainOptions{Enabled=false}; Frames(-1,5);
            check(!Draining.Active(m) && Near(Held(),held-4.5),"and draining turned off "+n);
            Draining.Options=new DrainOptions();
            Frames(-1,2); Put(pit,"pitStopOccupied",false); held=Held(); Frames(-1,3); Put(pit,"pitStopOccupied",true);
            check(!Draining.Active(m) && Near(Held(),held),"leaving the pit stops it "+n);
            Frames(-1,60);
            check(Held()==0 && !Draining.Active(m),"it ends at an empty tank "+n);
        }
    }
}
