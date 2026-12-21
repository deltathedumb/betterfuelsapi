using BetterFuelsApi;
using UnityEngine;
using UnityModManagerNet;

namespace CustomFuelExample
{
    public static class Entry
    {
        public static bool Load(UnityModManager.ModEntry mod)
        {
            Api.RegisterFuel(new Fuel {
                Id="sample.bio", Name="BIO OIL", Unit="L", Price=2.65f,
                MJPerUnit=32, KgPerUnit=.9f, IgnitionC=255, SustainC=145,
                Efficiency=.89f, MaxBurnPerSecond=.09f, AirKgPerUnit=12,
                Licenses=new LicenseRule { All=new[]{"job:Hazmat1"} }
            });
            Api.RegisterTank(new TankSpec{Fuel="sample.bio",Liveries=new[]{"YOUR_LIVERY_ID"},Capacity=200});
            Api.RegisterModel("sample.meter", ctx => {
                var model=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                model.transform.SetParent(ctx.Mount,false);
                model.transform.localPosition=new Vector3(0,1,0);
                model.transform.localScale=new Vector3(.65f,1,.65f);
                ctx.Interlock=car => car && car.rb && car.rb.velocity.sqrMagnitude>.01f ? "Stop vehicle" : null;
                var display=model.GetComponent<Renderer>().material;
                display.color=Color.gray;
                ctx.Terminal.FillStarted+=()=>display.color=Color.yellow;
                ctx.Terminal.FillStopped+=()=>display.color=Color.gray;
                return model;
            });
            Api.RegisterStop(new Stop{
                Id="sample.hb.bio",Fuel="sample.bio",Template="Oil",Equipment="platform",
                Yard="HB",Offset=new float[]{0,0,24},ModelOffset=new float[]{-3,0,0},
                Factory="sample.meter",Rate=8
            },mod.Path);
            Api.Delivered+=(ctx,car,units)=>{
                if(ctx.Definition.Fuel=="sample.bio")mod.Logger.Log(car.ID+" received "+units+" L of bio oil");
            };
            return true;
        }
    }

    // One instance per engine. Call Tick from the owning locomotive's simulation.
    public sealed class BurnerExample
    {
        readonly Burner burner=new Burner();
        public float Tick(TrainCar car,float simSeconds,float chamberC,float airKgPerSecond,float targetKW)
        {
            var tank=Api.GetTank(car,"sample.bio");
            var burn=burner.Step(tank,simSeconds,chamberC,airKgPerSecond,.08f,targetKW,.82f);
            return burn.PowerKW*1000; // watts for the engine or boiler input
        }
    }
}
