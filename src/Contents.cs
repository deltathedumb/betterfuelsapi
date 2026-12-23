using System;
using System.Collections.Generic;
using System.Linq;
using DV.ServicePenalty;
using DV.Simulation.Cars;
using LocoSim.Implementations;
using LocoSim.Resources;
using HarmonyLib;

namespace BetterFuelsApi
{
    public static partial class Api
    {
        static readonly AccessTools.FieldRef<SimController,SimulatedCarDebtTracker> Fees=
            AccessTools.FieldRefAccess<SimController,SimulatedCarDebtTracker>("debt");

        // How full a vehicle's own tank for a native group is, 0 to 1, or null when it has none.
        public static float? GetContents(TrainCar car,string group)
        {
            var tanks=Containers(car,group);
            float capacity=tanks.Sum(c=>c.capacity);
            return capacity>0?tanks.Sum(c=>c.amountReadOut.Value)/capacity:(float?)null;
        }
        // Set how full a vehicle's own tank for a native group (dv.diesel, dv.sand and so on) is, 0 to 1, and
        // optionally which grade is in it. With settleFees the new level counts as the level the vehicle came with,
        // so the player is neither charged nor credited for the change. False when the vehicle has no such tank.
        public static bool SetContents(TrainCar car,string group,float share,string fuelId=null,bool settleFees=true)
        {
            if(!(share>=0 && share<=1))throw new ArgumentOutOfRangeException(nameof(share));
            if(group==null || !Rules.Stock.TryGetValue(group,out var type))throw new ArgumentException("SetContents takes a native group");
            var grade=fuelId==null?null:GetFuel(fuelId);
            if(fuelId!=null && (grade?.Group!=group || grade.Circuit!=null))throw new ArgumentException(fuelId+" does not go in the "+group+" tank");
            var tanks=Containers(car,group);
            float capacity=tanks.Sum(c=>c.capacity);
            if(!(capacity>0))return false;
            float target=capacity*share,held=tanks.Sum(c=>c.amountReadOut.Value);
            if(grade!=null){ Draining.RemovePhysical(tanks,c=>true,held); held=tanks.Sum(c=>c.amountReadOut.Value); }
            if(held>target)Draining.RemovePhysical(tanks,c=>true,held-target);
            else if(held<target)
            {
                float left=target-held;
                var before=FillingGrade;
                try
                {
                    FillingGrade=grade;
                    foreach(var c in tanks)
                    {
                        float n=Math.Min(left,c.capacity-c.amountReadOut.Value);
                        if(n>0)c.refillExtIn.ExternalValueUpdate(n);
                        left-=Math.Max(0,n);
                        if(left<=0)break;
                    }
                }
                finally { FillingGrade=before; }
                EngineSounds.Delivered(car,group,fuelId==null?null:grade.Id,held,target-held-Math.Max(0,left));
            }
            if(settleFees && car.SimController && Fees(car.SimController)?.GetTrackedDebts() is DebtComponent[] fees)
                foreach(var fee in fees)
                    if(fee.Type==type)fee.ResetComponent(tanks.Sum(c=>c.amountReadOut.Value));
            return true;
        }
        static List<ResourceContainer> Containers(TrainCar car,string group)
        {
            var all=car && car.SimController?car.SimController.resourceContainerController?.resourceContainers:null;
            if(all==null || group==null || !Rules.Stock.TryGetValue(group,out var type))return new List<ResourceContainer>();
            return all.Where(c=>c!=null && c.resourceType.ConvertToDVResource()==type).ToList();
        }

        // How service points are laid out. Read when a save loads.
        public static TerminalOptions Terminals {get;}=new TerminalOptions();
    }
    public sealed class TerminalOptions
    {
        // The fluid tank selector, once a mod registers a fluid circuit.
        public bool FluidSelector=true;
        // With the selector: move sand in beside the repair terminals.
        public bool SandBesideRepairs;
        // With the selector: space before the first fuel terminal, in terminal widths, 0 to 3.
        public float FuelGap;
        // Put the diesel pump, and the outlets of other fuels, across the track from the terminals where there is room.
        public bool PumpsAcross;
        // Metres between pumps across the track, 0 to 5.
        public float PumpGap=.6f;
    }
}
