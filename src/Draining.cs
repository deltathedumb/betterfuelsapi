using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DV;
using DV.PitStops;
using DV.ThingTypes;
using LocoSim.Implementations;
using LocoSim.Resources;
using HarmonyLib;
using UnityEngine;

namespace BetterFuelsApi
{
    // How reversing a terminal lever drains a tank. Every value can change at any time.
    public sealed class DrainOptions
    {
        // Off leaves the game's own lever, which stops when the order is back to nothing.
        public bool Enabled=true;
        // Share of the tank drained per second. The game fills at 0.15.
        public float RatePerSecond=.15f;
        // Pause at zero after taking back a fill, so letting go a moment late costs nothing.
        public float PauseSeconds=.5f;
        internal void Check()
        {
            if(!Rules.Positive(RatePerSecond) || RatePerSecond>10)throw new ArgumentException("RatePerSecond must be above 0, up to 10");
            if(!Rules.NonNegative(PauseSeconds) || PauseSeconds>10)throw new ArgumentException("PauseSeconds must be 0 to 10");
        }
    }

    public static partial class Api
    {
        // True while a drain takes physical units, so grade-aware consumption patches skip their conversions.
        public static bool IsDraining => Draining.Physical;
        // Let reversed terminal levers drain tanks. Call again to change the options.
        public static void EnableDraining(DrainOptions options=null)
        {
            options=options??new DrainOptions();
            options.Check();
            Draining.Options=options;
            Main.EnableDraining();
        }
    }

    // The game stops a reversed lever once the order is back to nothing. With draining on, holding it there empties
    // the vehicle's tank instead, live and for nothing: the gauge falls while the lever is held and stops with it.
    internal static class Draining
    {
        internal static DrainOptions Options=new DrainOptions();
        [ThreadStatic] internal static bool Physical;

        // Withdraw physical units from native containers with IsDraining set. Returns units removed.
        internal static float RemovePhysical(IEnumerable<ResourceContainer> containers,Func<ResourceContainer,bool> match,float quantity)
        {
            if(containers==null || !Rules.Positive(quantity))return 0;
            float left=quantity;
            bool prior=Physical;
            try
            {
                Physical=true;
                foreach(var c in containers)
                {
                    if(c==null || !match(c))continue;
                    var n=Math.Min(left,c.amountReadOut.Value);
                    if(n>0)c.consumeExtIn.ExternalValueUpdate(n);
                    left-=n;
                    if(left<=0)break;
                }
            }
            finally{Physical=prior;}
            return quantity-Math.Max(0,left);
        }

        sealed class State
        {
            internal bool On;
            internal float Total,Hold;
            internal string Refusal;    // Why the lever does nothing while reversed, for the log.
            internal TrainCar Car;
        }
        static readonly ConditionalWeakTable<LocoResourceModule,State> States=new ConditionalWeakTable<LocoResourceModule,State>();
        static readonly AccessTools.FieldRef<SimulatedCarPitStopParameters,List<ResourceContainer>> Tanks=
            AccessTools.FieldRefAccess<SimulatedCarPitStopParameters,List<ResourceContainer>>("resourceContainers");
        internal static bool Active(LocoResourceModule m)=>States.TryGetValue(m,out var s) && s.On;
        internal static float Total(LocoResourceModule m)=>States.TryGetValue(m,out var s) && s.On?s.Total:0;
        internal static bool CanDrain(ResourceType type)=>Rules.Stock.ContainsValue(type) && Api.FuelGroups.FirstOrDefault(g=>g.Slot==type)?.Drainable!=false;

        // Take units of what this terminal sells out of the selected vehicle. Returns what came out, or 0 and why not.
        static float Take(LocoResourceModule m,PitStopStation station,float units,out string why)
        {
            why=null;
            var pit=station?station.pitstop:null;
            var car=pit && pit.IsOccupied?pit.SelectedCar:null;
            if(!car){ why="no vehicle"; return 0; }
            if(!m.IsReady){ why="not connected"; return 0; }
            float got;
            var t=Api.GetSharedTerminal(m);
            if(Binding.Modules.TryGetValue(m,out var binding) && binding.fuel!=null)
            {
                if(!binding.CanDrain(car)){ why="terminal locked"; return 0; }
                var tank=Api.GetTank(car,binding.fuel.Id);
                if(tank==null){ why="no tank for "+binding.fuel.Id; return 0; }
                got=tank.Consume(units);
            }
            else if(t?.SelectedCircuit!=null)
            {
                var fluid=Api.GetFluidReservoir(car,t.SelectedCircuit);
                if(fluid==null){ why="no tank for "+t.SelectedCircuit; return 0; }
                got=fluid.Consume(units);
            }
            else
            {
                var containers=pit.SelectedCarParams is SimulatedCarPitStopParameters p?Tanks(p):null;
                if(containers==null){ why="vehicle has no tanks"; return 0; }
                got=RemovePhysical(containers,c=>c.resourceType.ConvertToDVResource()==m.resourceType,units);
            }
            if(got<=0)why="tank empty";
            return got;
        }

        // One frame of the lever. flow is -1 reversed, 1 forward and 0 neutral. seconds is the length of the frame.
        internal static void Step(LocoResourceModule m,PitStopStation station,int flow,float seconds,float now)
        {
            States.TryGetValue(m,out var s);
            if(flow>=0 || !Options.Enabled || !(m.AbsoluteMaxValue>0) || (!CanDrain(m.resourceType) && !Binding.Modules.TryGetValue(m,out _)))
            {
                if(s!=null){ Stop(m,s); s.Refusal=null; }
                return;
            }
            if(s==null)States.Add(m,s=new State());
            if(m.UnitsToBuy>0){ s.Hold=now+Options.PauseSeconds; return; }   // The game is taking back a pending fill.
            if(now<s.Hold && s.Hold<=now+Options.PauseSeconds+1)return;
            float got=Take(m,station,m.AbsoluteMaxValue*Options.RatePerSecond*seconds,out var why);
            if(got>0)
            {
                if(!s.On){ s.On=true; s.Total=0; s.Car=station.pitstop.SelectedCar; }
                s.Total+=got; s.Refusal=null;
                return;
            }
            Stop(m,s);
            if(s.Refusal!=why){ s.Refusal=why; Main.Log("Drain at "+Name(m)+": nothing to do, "+why); }
        }
        static void Stop(LocoResourceModule m,State s)
        {
            if(!s.On)return;
            s.On=false;
            Main.Log("Drained "+s.Total.ToString("0.#")+" at "+Name(m)+" from "+(s.Car && s.Car.logicCar!=null?s.Car.logicCar.ID:"?"));
        }
        static string Name(LocoResourceModule m)
        {
            try { return Place(m); } catch { return m.resourceType.ToString(); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        static string Place(LocoResourceModule m)=>Locations.Yard(m.transform.position)+" "+m.name;

        [HarmonyPatch(typeof(LocoResourceModule),"Update")]
        internal static class Flow
        {
            // The game sees no order moving, so it would fade the flow sound out. Keep it up while draining.
            static void Prefix(LocoResourceModule __instance,LayeredAudio[] ___audioSourcesPerFlow,float[] ___flowVolume)
            {
                if(!Active(__instance) || ___audioSourcesPerFlow==null)return;
                for(int i=0;i<___audioSourcesPerFlow.Length;i++)
                    if(___audioSourcesPerFlow[i]){ ___flowVolume[i]=1; break; }
            }
            static void Postfix(LocoResourceModule __instance,int ___flowMultiplier,PitStopStation ___pitStopStation)
            {
                if(TimeUtil.IsFlowing && (___flowMultiplier<0 || Active(__instance)))
                    Step(__instance,___pitStopStation,___flowMultiplier,Time.deltaTime,Time.time);
            }
        }
        [HarmonyPatch(typeof(LocoResourceModule),"UpdateStatusText")]
        internal static class Status
        {
            [HarmonyPriority(Priority.Last)]
            static void Postfix(LocoResourceModule __instance)
            {
                var m=__instance;
                if(!Active(m))return;
                m.statusText.color=m.colActive;
                m.statusText.text="DRAINING";
                m.differenceValueText.text="-"+Total(m).ToString("N2");
            }
        }
    }
}
