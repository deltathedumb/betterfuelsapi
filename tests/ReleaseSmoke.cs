using System;
using System.Linq;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using BetterFuelsApi;
using UnityModManagerNet;

class Smoke
{
    static int Hooks() => Harmony.GetAllPatchedMethods().Count(m=>Harmony.GetPatchInfo(m).Owners.Any(x=>x.StartsWith("net.pixelateddream.BetterFuelsApi.")));
    static void Verify(bool ok,string title)
    {
        if(!ok) throw new Exception(title);
        Console.WriteLine("PASS "+title);
    }
    static void Main()
    {
        Console.WriteLine(typeof(Api).Assembly.FullName);
        var entry=(UnityModManager.ModEntry)RuntimeHelpers.GetUninitializedObject(typeof(UnityModManager.ModEntry));
        var dir=Path.Combine(Path.GetTempPath(),"bfatest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir,"Packs"));
        try
        {
            AccessTools.Field(entry.GetType(),"Path").SetValue(entry,dir);
            File.WriteAllText(Path.Combine(dir,"Packs","old.json"),"{\"Stops\":[{\"Id\":\"old\",\"Fuel\":\"dv.oil\",\"Offset\":[1,2,3]}]}");
            Verify(BetterFuelsApi.Main.Load(entry),"dependency load");
            Verify(entry.OnGUI==null && entry.OnFixedGUI==null && entry.OnUpdate==null && entry.OnFixedUpdate==null && entry.OnLateUpdate==null,"no standalone UI or update callbacks");
            Verify(Hooks()==0 && Api.GetStopStatus("old")=="Unregistered" && !Api.RegisteredFuels.Any(),"zero standalone patches or content, legacy Packs ignored");
            Verify(Directory.GetFiles(dir,"*",SearchOption.AllDirectories).Length==1,"no new files at startup");
            Verify(!typeof(Api).Assembly.GetReferencedAssemblies().Any(x=>x.Name=="UnityEngine.IMGUIModule"),"no IMGUI assembly reference");
            Api.RegisterDefinitions("{\"Fuels\":[{\"Id\":\"author.grade\",\"Name\":\"Grade\",\"Unit\":\"L\",\"MJPerUnit\":35,\"Price\":2}]}");
            Verify(Hooks()==0 && Api.GetFuel("author.grade")!=null,"data registration needs no game patches");
            Api.RegisterTank(new TankSpec{Liveries=new[]{"A"},Fuel="author.grade",Capacity=50});
            Verify(Hooks()==5 && entry.OnUpdate==null,"only tank hooks activated");
            Api.RegisterBurner(new BurnerSpec{Liveries=new[]{"A"},Priority=new[]{"author.grade"}});
            Verify(Hooks()==7 && entry.OnUpdate==null,"steam hooks activated on demand");
            Api.RegisterEngine(new EngineSpec{Liveries=new[]{"B"},DieselPriority=new[]{"author.grade"}});
            Verify(Hooks()==12 && entry.OnUpdate==null,"engine hooks activated on demand");
            Api.RegisterStop(new Stop{Id="author.1",Fuel="author.grade",Offset=new float[]{0,0,12}});
            Api.RegisterStop(new Stop{Id="author.2",Fuel="author.grade",Offset=new float[]{0,0,24}});
            Verify(Hooks()==18 && entry.OnUpdate?.GetInvocationList().Length==1 && entry.OnGUI==null,"two stops share one update callback and all 18 methods bind");
            Api.RegisterFuel(new Fuel{Id="author.b20",Name="B20",Unit="L",MJPerUnit=35,Price=2,Group="dv.diesel"});
            Verify(Hooks()==20 && entry.OnUpdate.GetInvocationList().Length==1 && entry.OnGUI==null,"shared grades compose with custom stations without extra polling");
            Api.EnableRadioDrain();
            Api.EnableRadioDrain(5);
            Verify(Hooks()==21 && entry.OnUpdate.GetInvocationList().Length==1 && entry.OnGUI==null,"radio drain adds one radio hook and no polling");
        }
        finally {Directory.Delete(dir,true);}
    }
}
