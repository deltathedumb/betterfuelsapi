using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;

namespace BetterFuelsApi
{
    public static partial class Api
    {
        static Func<string,string,float?> stockLevel;
        static Action<string,string,float> stockSold;
        // Lets one mod limit yard grades (fuels with TerminalYards) to a stock it manages.
        // available(yard,fuelId) returns the units on hand, or null for no limit.
        // sold(yard,fuelId,units) runs on the main thread after a paid delivery of that grade.
        // set(yard,fuelId,units), optional, puts a level directly: the debug controls use it. The provider clamps
        // units to its capacity, so float.MaxValue means full.
        public static void RegisterStock(Func<string,string,float?> available,Action<string,string,float> sold,Action<string,string,float> set=null)
        {
            if(available==null)throw new ArgumentNullException(nameof(available));
            if(stockLevel!=null)throw new InvalidOperationException("A stock provider is already registered.");
            stockLevel=available;
            stockSold=sold;
            stockSet=set;
        }
        static Action<string,string,float> stockSet;
        internal static bool CanSetStock => stockSet!=null;
        internal static void SetStock(string yard,string fuelId,float units)
        {
            try { stockSet?.Invoke(yard,fuelId,Math.Max(0,units)); }
            catch(Exception e){ Main.WarnOnce("Stock set "+yard+" / "+fuelId+": "+e.Message); }
        }
        // Units of a yard grade on hand at a yard, or null when the grade is unlimited there.
        public static float? GetStock(string yard,string fuelId)
        {
            if(stockLevel==null || string.IsNullOrEmpty(yard) || GetFuel(fuelId)?.Dedicated!=true)return null;
            try
            {
                var v=stockLevel(yard,fuelId);
                return v.HasValue ? Math.Max(0,v.Value) : (float?)null;
            }
            catch(Exception e){ Main.WarnOnce("Stock "+yard+" / "+fuelId+": "+e.Message); return null; }
        }
        internal static void Sold(string yard,string fuelId,float units)
        {
            if(stockSold==null || !Rules.Positive(units))return;
            try { stockSold(yard,fuelId,units); }
            catch(Exception e){ Main.WarnOnce("Stock sale "+yard+" / "+fuelId+": "+e.Message); }
        }
    }

    public sealed partial class SharedTerminal
    {
        // Stock of the selected yard grade at this terminal's yard, or null when unlimited.
        public float? Stock => Guarded ? Api.GetStock(Yard,SelectedId) : null;
        // Units on order at this terminal, leaving out one vehicle row (-1 counts every row).
        internal float Ordered(int except)
        {
            var rows=Rows(Module);
            float sum=0;
            for(int i=0;i<rows.Count;i++) if(i!=except && rows[i].unitsToBuy>0) sum+=rows[i].unitsToBuy;
            return sum;
        }
        internal bool WithinStock()
        {
            var stock=Stock;
            return !stock.HasValue || Ordered(-1)<=stock.Value+1e-3f;
        }
        internal string Notice;
        internal float NoticeUntil;
        internal static LocoResourceModule saleModule;
        internal static string saleYard,saleId;
        internal static float saleUnits;
    }
}
