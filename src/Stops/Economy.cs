using System;
using System.Collections.Generic;
using System.Linq;
using DV.InventorySystem;
using DV.Utils;

namespace ServiceAPI
{
    // What building with the comms radio costs under a difficulty.
    public enum BuildCost { Off, Free, Cheap, Normal, Expensive }

    internal static class Economy
    {
        internal static readonly string[] Names={"Not allowed","Free","Cheap (50%)","Normal","Expensive (200%)"};
        internal static float Factor(BuildCost c)=>c==BuildCost.Cheap?.5f:c==BuildCost.Normal?1:c==BuildCost.Expensive?2:0;
        // For the game's own difficulties. A custom one starts at Normal.
        internal static BuildCost Default(string difficulty)=>difficulty=="Comfort"?BuildCost.Cheap:difficulty=="Realistic"?BuildCost.Expensive:BuildCost.Normal;
        internal static string Difficulty
        {
            get
            {
                try { var m=SingletonBehaviour<SaveGameManager>.Instance; return m && m.Difficulty!=null?m.Difficulty.Name:null; }
                catch { return null; }
            }
        }
        internal static BuildCost Current=>Main.Settings.CostFor(Difficulty);
        internal static bool Allowed=>Main.Settings.RadioBuilding && Current!=BuildCost.Off;
        static int Round(double v)=>(int)(Math.Round(v/50)*50);
        internal static int Of(float basePrice)=>Round(basePrice*Factor(Current));
        internal static int NewStop=>Of(Main.Settings.StopPrice);
        internal static int Terminal(string id)=>Of(Main.Settings.PriceOf(id));
        internal static int Terminals(IEnumerable<string> ids)=>ids.Sum(Terminal);
        internal static int Refund(int paid)=>Round(paid*Math.Max(0,Math.Min(100,Main.Settings.RefundPercent))/100.0);

        internal static double Money=>SingletonBehaviour<Inventory>.Instance?SingletonBehaviour<Inventory>.Instance.PlayerMoney:0;
        internal static bool Pay(int amount)=>amount<=0 || SingletonBehaviour<Inventory>.Instance.RemoveMoney(amount);
        internal static void Give(int amount){ if(amount>0)SingletonBehaviour<Inventory>.Instance.AddMoney(amount); }
        internal static string Text(int amount)=>amount<=0?"FREE":"$"+amount.ToString("N0",System.Globalization.CultureInfo.InvariantCulture);
    }
}
