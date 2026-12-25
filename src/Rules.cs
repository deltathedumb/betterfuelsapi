using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DV.ThingTypes;

namespace ServiceAPI
{
    // Checks shared by everything that can be registered.
    internal static class Rules
    {
        // The game's own fuels, and the resource each one is.
        internal static readonly Dictionary<string,ResourceType> Stock=new Dictionary<string,ResourceType>{
            {"dv.diesel",ResourceType.Fuel},{"dv.water",ResourceType.Water},{"dv.coal",ResourceType.Coal},
            {"dv.charge",ResourceType.ElectricCharge},{"dv.oil",ResourceType.Oil},{"dv.sand",ResourceType.Sand}};
        // What a terminal on a service stop can sell.
        internal static readonly ResourceType[] Resources={ResourceType.Fuel,ResourceType.Oil,ResourceType.Sand,ResourceType.Water,ResourceType.Coal,ResourceType.ElectricCharge,
            ResourceType.Car_DMG,ResourceType.Wheels_DMG,ResourceType.MechanicalPowertrain_DMG,ResourceType.ElectricalPowertrain_DMG};
        // Whether stops with an oil terminal get a tank selector.
        internal static bool TankSelectors;
        internal static void Id(string s)
        {
            if(s==null || !Regex.IsMatch(s,@"^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,95}\z"))throw new ArgumentException("Invalid ID "+(s??"(none)"));
        }
        internal static bool Finite(float v)=>!float.IsNaN(v) && !float.IsInfinity(v);
        internal static bool NonNegative(float v)=>Finite(v) && v>=0;
        internal static bool Positive(float v)=>Finite(v) && v>0;
        internal static bool ValidLife(float q)=>q>=.1f && q<=4f;
        internal static void Vector(float[] v,string what="A position, offset or rotation")
        {
            if(v==null || v.Length!=3 || !v.All(Finite))throw new ArgumentException(what+" must be [x, y, z]");
        }
        internal static string AssetPath(string folder,string path)
        {
            if(string.IsNullOrWhiteSpace(folder))throw new ArgumentException("A file in a definition needs the folder of the mod it belongs to");
            var root=Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
            var file=Path.GetFullPath(Path.Combine(root,path));
            if(Path.IsPathRooted(path) || !file.StartsWith(root,StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A file in a definition must be inside its mod's folder");
            return file;
        }
    }
}
