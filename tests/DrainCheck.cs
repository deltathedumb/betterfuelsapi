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

// Runs the terminal lever frame by frame against real containers: fill, reverse through zero, drain, forward, pay, cancel.
static class DrainCheck
{
    static T Blank<T>()=>(T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
    static void Put(object o,string field,object value)=>AccessTools.Field(o.GetType(),field).SetValue(o,value);
    static bool Allow(ref bool __result){ __result=true; return false; }
    static bool Near(double a,double b)=>Math.Abs(a-b)<.01;

    static LocoResourceModule m;
    static PitStopStation station;
    static float clock;
    static string message;
    // What the game does with the lever, then what the API adds. Half a second at 10 units a second.
    static void Frame(int flow)
    {
        clock+=.5f;
        if(!Draining.Has(m))
        {
            float held=((LocoParameterData)AccessTools.Field(typeof(LocoResourceModule),"locoParamData").GetValue(m)).value;
            m.Data.unitsToBuy=Math.Max(m.BuyMinLimit,Math.Min(100-held,m.Data.unitsToBuy+flow*5));
        }
        Draining.Step(m,station,flow,5,clock,out message);
    }
    static void Frames(int flow,int n){ for(int i=0;i<n;i++)Frame(flow); }
    static bool Commit()=>(bool)AccessTools.Method(typeof(Draining.Commit),"Prefix").Invoke(null,new object[]{m});
    static void Approve()=>Draining.Get(m).Approved=true;

    internal static void Test(Harmony h,Action<bool,string> check)
    {
        h.Patch(AccessTools.Method(typeof(Api),"HasLicense"),prefix:new HarmonyMethod(typeof(DrainCheck),nameof(Allow)));
        foreach(var type in new[]{ResourceType.Fuel,ResourceType.Oil,ResourceType.Water})
        {
            var kind=type==ResourceType.Fuel?ResourceContainerType.FUEL:type==ResourceType.Oil?ResourceContainerType.OIL:ResourceContainerType.WATER;
            PortDefinition Port(string id,PortType io=PortType.READONLY_OUT)=>new PortDefinition(io,PortValueType.FUEL,id);
            var tank=new ResourceContainer("tank",kind,50,100,Port("IN",PortType.EXTERNAL_IN),Port("USE",PortType.EXTERNAL_IN),Port("AMT"),Port("LEVEL"),Port("CAP"));
            var pit=Blank<PitStop>(); station=Blank<PitStopStation>(); station.pitstop=pit;
            var car=Blank<TrainCar>(); var parameters=Blank<SimulatedCarPitStopParameters>();
            Put(parameters,"resourceContainers",new List<ResourceContainer>{tank});
            Put(pit,"carList",new List<TrainCar>{car});
            Put(pit,"paramsList",new List<CarPitStopParametersBase>{parameters});
            Put(pit,"pitStopOccupied",true);
            m=Blank<LocoResourceModule>(); m.resourceType=type;
            var row=new CashRegisterModule.CashRegisterModuleData{car=car,pricePerUnit=3,resourceName="STOCK"};
            Put(m,"resourceData",new List<CashRegisterModule.CashRegisterModuleData>{row});
            Put(m,"locoParamData",new LocoParameterData(50,100));
            Put(m,"pitStopStation",station);
            float Held()=>tank.amountReadOut.Value;
            string n=type.ToString().ToLowerInvariant();

            Frames(1,2);
            check(Near(row.unitsToBuy,10) && !Draining.Has(m),"lever fills as usual "+n);
            Frames(-1,2);
            check(Near(row.unitsToBuy,0) || Draining.Has(m),"reversing takes back the fill "+n);
            Frames(-1,4);
            if(type==ResourceType.Water){ check(!Draining.Has(m) && row.unitsToBuy==0,"water still stops at zero"); continue; }
            check(Draining.Has(m) && Api.PendingDrain(m)>=20 && row.unitsToBuy==Api.PendingDrain(m) && row.pricePerUnit==0 && row.resourceName=="DRAIN STOCK","holding on goes into the tank without letting go "+n);
            check(Near(Held(),50) && m.GetTotalPrice()==0,"nothing leaves the tank or costs money before paying "+n);
            Frames(-1,30);
            check(Near(Api.PendingDrain(m),50),"stops at an empty tank "+n);
            Frame(0); Frames(1,4);
            check(Near(Api.PendingDrain(m),30),"forward undoes a drain "+n);
            Frames(1,6);
            check(!Draining.Has(m) && row.pricePerUnit==3 && row.resourceName=="STOCK","back at zero the order is clean "+n);
            Frames(1,2);
            check(row.unitsToBuy>0 && !Draining.Has(m),"and forward fills again "+n);
            row.unitsToBuy=0; Frames(-1,3); Frame(0);
            var quantity=Api.PendingDrain(m);
            check(quantity>0 && !Commit() && Near(Held(),50),"unpaid drain changes nothing "+n);
            Approve(); Commit();
            check(Near(Held(),50-quantity) && !Draining.Has(m) && row.unitsToBuy==0 && row.pricePerUnit==3,"paying removes exactly what was shown "+n);
            Commit();
            check(Near(Held(),50-quantity),"and only once "+n);
            Frames(-1,2); Put(pit,"pitStopOccupied",false); Frame(-1); Put(pit,"pitStopOccupied",true);
            check(!Draining.Has(m) && row.unitsToBuy==0 && row.pricePerUnit==3,"leaving the pit cancels the drain "+n);
            tank.consumeExtIn.ExternalValueUpdate(Held()); clock+=5; Frames(-1,3);
            check(!Draining.Has(m) && message==null,"an empty tank leaves the game's own EMPTY "+n);
        }
    }
}
