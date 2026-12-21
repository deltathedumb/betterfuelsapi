using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Linq;
namespace BetterFuelsApi
{
    public struct BurnResult
    {
        public float Units, ChemicalMJ, UsefulMJ, PowerKW, AirKg;
        public float WasteMJ => ChemicalMJ-UsefulMJ;
        public bool Burning => Units>0;
    }

    // Game simulation units. Air is supplied as a mass rate. Temperature is supplied by the chamber.
    public sealed class Burner
    {
        public bool Lit {get;private set;}
        private Tank last;
        public void Extinguish(){ Lit=false; last=null; }
        public BurnResult Step(Tank tank,float seconds,float chamberC,float airKgPerSecond,
            float maxFeedPerSecond,float requestedKW,float applianceEfficiency=1)
        {
            if (!Rules.Positive(seconds)) return default;
            if (tank==null || !Rules.Finite(chamberC) || !Rules.NonNegative(airKgPerSecond)
                || !Rules.Positive(maxFeedPerSecond) || !Rules.Positive(requestedKW)
                || !Rules.Positive(applianceEfficiency) || applianceEfficiency>1)
            { Extinguish(); return default; }
            var f=tank.Fuel;
            if (!f.Combustible || chamberC < (Lit && last==tank ? f.SustainC : f.IgnitionC) || f.MJPerUnit<=0)
            { Extinguish(); return default; }
            double useful=(double)f.MJPerUnit*f.Efficiency*applianceEfficiency;
            double rate=Math.Min(f.MaxBurnPerSecond,maxFeedPerSecond);
            if (f.AirKgPerUnit>0) rate=Math.Min(rate,airKgPerSecond/(double)f.AirKgPerUnit);
            rate=Math.Min(rate,requestedKW/(1000*useful));
            float units=tank.Consume((float)Math.Min(tank.precise,rate*seconds));
            Lit=units>0 && tank.precise>0;
            last=tank;
            return new BurnResult{Units=units,ChemicalMJ=units*f.MJPerUnit,UsefulMJ=(float)(units*useful),
                PowerKW=(float)(units*useful*1000/seconds),AirKg=units*f.AirKgPerUnit};
        }
    }

    public sealed class BurnerSpec
    {
        public string[] Liveries=Array.Empty<string>(), Priority=Array.Empty<string>();
        public string FireboxId, DemandPort;
        public float MaxKW=1800, FeedPerSecond=0.08f, Efficiency=0.78f, ForcedAirKgPerSecond=1,
            PilotC=400, DefaultDemand=0.5f, FlameC=1100;
        internal void Check()
        {
            if (Liveries.Length==0 || Priority.Length==0 || Liveries.Any(string.IsNullOrWhiteSpace)
                || !Rules.Positive(MaxKW) || !Rules.Positive(FeedPerSecond) || !Rules.Positive(Efficiency)
                || Efficiency>1 || !Rules.NonNegative(ForcedAirKgPerSecond) || !Rules.Finite(PilotC)
                || !Rules.Positive(FlameC)||!Rules.NonNegative(DefaultDemand) || DefaultDemand>1)
                throw new ArgumentException("Invalid burner");
            foreach(var id in Priority) Rules.Id(id);
        }
    }
}
