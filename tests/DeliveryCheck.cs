using System;
using System.Collections.Generic;
using HarmonyLib;
using BetterFuelsApi;
using DV.CashRegister;
using DV.ThingTypes;
using DV.PitStops;
using Newtonsoft.Json.Linq;
using System.Runtime.Serialization;

static class DeliveryCheck
{
    static T Blank<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
    // These objects are managed test fixtures. They have no Unity scene or native instances.
    static bool Alive(UnityEngine.Object __0, ref bool __result)
    { __result=!object.ReferenceEquals(__0,null);return false; }

    internal static void Test(Harmony h,Action<bool,string> check)
    {
        h.Patch(AccessTools.Method(typeof(UnityEngine.Object),"IsNativeObjectAlive"),
            prefix:new HarmonyMethod(typeof(DeliveryCheck),"Alive"));
        var car=Blank<TrainCar>();
        var tank=Api.AttachTank(car,"check.collision",50,5);
        var m=Blank<LocoResourceModule>();
        var pit=Blank<PitStop>();
        var parameters=Blank<SimulatedCarPitStopParameters>();
        var station=Blank<PitStopStation>();station.pitstop=pit;
        var reg=Blank<CashRegisterWithModules>();
        m.resourceType=ResourceType.Oil;
        var row=new CashRegisterModule.CashRegisterModuleData{unitsToBuy=12,pricePerUnit=3,car=car};
        var context=new StopContext{Definition=new Stop{Fuel="check.collision"},Station=station,Register=reg,Terminal=m};
        var b=new Binding(context);
        AccessTools.Field(typeof(PitStop),"paramsList").SetValue(pit,new List<CarPitStopParametersBase>{parameters});
        AccessTools.Field(typeof(LocoResourceModule),"pitStopStation").SetValue(m,station);
        AccessTools.Field(typeof(LocoResourceModule),"resourceData").SetValue(m,new List<CashRegisterModule.CashRegisterModuleData>{row});
        m.OnResourceBought+=station.UpdateParameter;
        check(m.GetTotalPrice()==36 && tank.Amount==5,"native basket alone delivers nothing");
        station.UpdateParameter(parameters,ResourceType.Oil,12);
        check(tank.Amount==5,"unapproved delivery ignored");
        // Simulate the checkout approval boundary. No cash, receipt or scene is mocked as working.
        var approval=(Dictionary<CarPitStopParametersBase,CashRegisterModule.CashRegisterModuleData>)
            AccessTools.Field(typeof(Binding),"approved").GetValue(b);
        approval.Add(parameters,row);
        m.GetBoughtResource();
        check(tank.Amount==17 && m.GetTotalPrice()==0,"B99 GetBoughtResource event delivers and resets");
        station.UpdateParameter(parameters,ResourceType.Oil,12);
        check(tank.Amount==17,"delivery cannot replay");
        var json=new JObject();Api.Save(car,json);
        var next=Blank<TrainCar>();Api.Restore(next,(JObject)json["carState"]);
        check(Api.AttachTank(next,"check.collision",50).Amount==17,"custom tank save round trip");
        var smaller=Blank<TrainCar>();Api.Restore(smaller,(JObject)json["carState"]);
        check(Api.AttachTank(smaller,"check.collision",10).Amount==10,"smaller replacement tank clamps");
    }
}
