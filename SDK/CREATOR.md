# BetterFuelsApi creator guide

## Register from your mod

Add BetterFuelsApi to your UMM dependencies. Register your content on the Unity main thread after the API loads and before the world loads. Installing the runtime alone attaches no game hooks. The runtime has no player settings, hotkeys, content directory, automatic JSON scanning or placement editor.

```json
"Requirements": ["BetterFuelsApi-0.2.1"]
```

Call the C# methods directly as shown in SampleMod.cs or explicitly pass your mod's definitions as a JSON string. The following example goes inside the dependent mod's Load method. Include PumpExample.cs in that project to provide the model factory. Place your edited S040-Oil.json next to your own mod DLL.

```csharp
CustomFuelExample.PumpExample.Register();
string file = System.IO.Path.Combine(mod.Path, "S040-Oil.json");
BetterFuelsApi.Api.RegisterDefinitions(System.IO.File.ReadAllText(file), mod.Path);
```

The caller controls the file path and whether JSON is used at all. The second argument is required when a definition references an AssetBundle. Register model factories before their stops. Use the real livery ID and check the example coordinates in a sandbox. The SDK does not ship a vehicle or a prefab bundle.

For debugging, call Api.GetServicePointReport() once from a loaded world to obtain nearby livery IDs, license IDs, loaded donor paths, trigger pivots and orientations. This returns text to your mod without opening a window or writing a file. Api.GetStopStatus(id) returns the current placement status. Avoid querying the full report every frame.

## Definition format

Use a JSON object containing any combination of Fuels, Tanks, Stops, Burners and Engines arrays. The five SDK examples are inputs for a dependent mod. Give every fuel and stop a unique, stable ID of up to 96 letters, numbers, dots, underscores or hyphens, beginning with a letter or number. The dv. prefix belongs to the game. ID matching is case sensitive. Unknown JSON properties reject the pack. Check the UMM log before loading a career.

### Fuel properties

| Field | Meaning |
| --- | --- |
| Id, Name, Unit | Registry ID, short terminal label and unit, for example L or kg |
| Group | Optional shared terminal group ID |
| StockPriceFactor | Optional positive native price multiplier. If omitted the grade uses Price. |
| Kind | combustible by default. electric and inert bypass combustion. |
| Price | Positive money per unit, before stop adjustments |
| KgPerUnit | Mass added per stored unit when DV recalculates resource mass |
| MJPerUnit | Stored chemical energy per unit. Required for combustible grades. For electric resources this is stored energy only. |
| IgnitionC, SustainC | Minimum chamber temperature for ignition and continued burning in degrees Celsius. Defaults are 250 and 150. Set both for low-temperature fuels. |
| Efficiency | Fraction from above zero to one, applied before the equipment's efficiency |
| MaxBurnPerSecond | Maximum fuel units per second. Default 1. |
| AirKgPerUnit | Air requirement in kg per unit. Zero disables the air limit in the generic burner. |
| PowerRatio | Diesel output multiplier at a corresponding consumption cost, capped by the engine. Default 1. |
| Licenses | Optional purchase rules |

The example grades use fictional game balancing. For the S040 example the useful heat per litre is 35 × 0.86 × 0.78 = 23.478 MJ for standard oil and 39 × 0.95 × 0.78 = 28.899 MJ for premium. At 1,100 kW this works out to about 169 and 137 L/h respectively. At maximum flow with enough air, the burner can deliver about 1,409 and 2,200 kW. The second figure is capped by the appliance. Boiler and drivetrain limits still apply.

### Sharing a terminal in 0.2.1

Register a fuel with a Group before the world loads. An existing diesel hose needs only a fuel definition. No stop or custom tank is required for this path.

```csharp
Api.RegisterFuel(new Fuel {
    Id = "example.mix", Name = "MIX", Group = "dv.diesel",
    Unit = "L", Price = 3, StockPriceFactor = 0.94f,
    KgPerUnit = 0.85f, MJPerUnit = 34.56f
});
```

Native groups are dv.diesel, dv.coal, dv.water, dv.oil, dv.sand and dv.charge. Use the stock container's units. Diesel and coal require combustible grades. The charging group requires electric grades. A custom stop whose initial fuel has a Group can switch among matching custom tanks using the same hardware. Use your own group ID for unrelated equipment. A custom tank must exist for each selected custom grade. Ungrouped definitions keep their 0.2.0 behavior.

- Api.GetFuelGroup(group) lists registered grades. Api.SharedTerminals returns active modules. Api.GetSharedTerminal(module) looks up one. Query on the Unity main thread after connection.
- SharedTerminal provides Module, Station, Car, Native, Group, DefaultId, SelectedId, Choices, BasePrice and HasBasket. Choices starts with the default and includes locked grades. Use Api.MissingLicense(id) to explain locks.
- Call terminal.TrySelect(id, out string reason) from your mod's own input. The module must be connected and occupied. One selection applies across its basket. Pending orders, a mismatched group or missing license prevent a switch. The selection resets on exit. The native price and receipt label reflect the choice. StockPriceFactor multiplies the native price when supplied. Zero-cost service stays free. Custom stops use their configured price rules.
- During synchronous delivery Api.CurrentDelivery identifies the shared terminal. Check its Native, Group and SelectedId inside a refill handler. Read the actual quantity accepted by each container. The delivery context clears when GetBoughtResource exits. Use Api.GetFuel only for custom IDs. The built-in default is represented by its dv. ID.
- Native containers store ordinary game units. The consuming mod owns grade-specific behavior and persistence. See ValleyFuelGrades/src/Blend.cs and CoalFlow.cs for a complete example. Installing the API by itself exposes no selector.

### License rules

```json
"Licenses": {
  "All": ["job:Hazmat1"],
  "Any": ["general:S060", "general:SH282"]
}
```

This requires Hazmat 1 and either steam license. Each new stop also honors the native Manual Service requirement. Fuel and stop rules apply together. Empty lists impose no extra condition. Use the IDs returned by Api.GetServicePointReport(). Extra entries from other mods work when registered with DV's license manager. For an external permission use custom:company.permit and register a C# ownership check. Unknown requirements stay locked. No license is purchased or granted by BetterFuelsApi.

### Tanks

A tank requires Fuel, Liveries and Capacity. Initial defaults to 0. The key is one car plus one fuel ID. Each custom tank has its own capacity. Separate API tanks do not blend automatically. Restore clamps to the current capacity. One tank per fuel per livery is supported. The vehicle must carry a native CarPitStopParametersBase for the green selector to see it. To sell stock resources use the matching native container and IDs below.

### Stop definitions

| Template | Stock Fuel | Stock device |
| --- | --- | --- |
| Fuel | dv.diesel | Diesel hose |
| ElectricCharge | dv.charge | Charging cable |
| Coal | dv.coal | Coal delivery |
| Water | dv.water | Water spout |
| Oil | dv.oil | Lubricating oil |
| Sand | dv.sand | Sand |

A custom Fuel ID can use any Template. The template controls the original receiver type and physical hardware. A stock fuel must match the template. Custom amounts stay separate from the original container.

- Id, Fuel and exactly one of Absolute or Offset are required. Enabled defaults to true. Template defaults to Oil. KeepOtherModules defaults to false. Set it to true to keep other services on the new copy. The target slot alone gets the custom rules.
- Absolute is one world XYZ position in metres, independent of origin shifts. Yaw is absolute in degrees. Offset is a local XYZ displacement from each matching source's PitStop trigger pivot, with a relative Yaw. An unfiltered offset can create many stops.
- Yard restricts the donor to the nearest station's YardID. SourceContains filters the donor hierarchy path. SourceNear and SourceRadius select a donor near an absolute XYZ with default radius 30 m. An absolute stop uses the first eligible loaded template. A relative stop streams with its parent.
- Rate is units per second. Zero uses DV's 15 percent of capacity per second. Price overrides the fuel or native price. PriceMultiplier scales that result. Licenses applies to the new target slot.
- Equipment can be stock, platform, ray or plug. Stock preserves original hardware. Platform relies on the native vehicle selection and trigger. Ray and plug use a model with the appropriate attachment below. The green selector, valve, indicators, register and receipt flow remain native.
- Hide is an array of exact child paths relative to the cloned station root from Api.GetServicePointReport(). Use it to hide leftover scenery or disconnected tower meshes. Do not hide control components, supporting parents or trigger colliders. Some layouts share building meshes with the donor. Inspect the clone before release.
- The API copies a complete service point from the scene. A donor with shared controls outside the isolated hierarchy, another register or a full station controller inside the same root can be rejected. No imitation terminal is substituted.

### Models

Use Factory with a registered C# key, or Bundle and Prefab together. The SDK example factory betterfuelsapi.pump uses a scripted column, delivery arm, Flow indicator and Outlet transform. ModelOffset and ModelRotation are local XYZ and Euler angles relative to the trigger pivot. Scale is uniform. FlowObject is a path relative to the model root, activated while filling. A C# factory may register other animations through Terminal.FillStarted, FillStopped, DrainStarted and DrainStopped.

1. Build the model at metre scale in a Unity version compatible with the game. Use shaders supported by DV. Put an empty transform at the spout pointing local positive Z toward the receiver. Build a Windows x64 AssetBundle. The source kit includes SDK/BuildBetterFuelsApiBundle.cs for the Editor folder.
2. Put the bundle under the asset directory passed by your mod. Set Bundle to the relative filename and Prefab to the asset name returned by Unity, including the assets/ path. The example uses pellets.bundle and assets/pellets/tower.prefab. No model bundle is included.
3. For ray use RayOrigin and RayLength. The outlet uses DV's native laser target layer, LocoResourceReceiver tag and matching template ResourceType. Set the car's receiver accordingly. For plug provide a fully configured DV PluggableObject, matching PlugSocket and SocketTag. A mesh alone has no grabbing or rope behavior. Use a C# factory to assemble game-specific components when importing a plain prefab.
4. For a custom action, build the model below context.Mount and assign context.Interlock. Return null to allow flow or a short status message to block it. This is evaluated for the selected car and at checkout. Keep it quick and free of side effects.

### Simulation adapters

Burners binds the first native Firebox on each listed livery, optionally restricted by FireboxId. Priority lists custom tank IDs in order. The adapter tries the first available combustible grade. An unignitable chosen grade needs more heat or another selection. Use the native ignition and extinguish controls or Api.GetBurner(car).Ignite() and Stop(). Ignition supplies PilotC for one tick. A dry tank, failed ignition, loss of air, zero demand, broken boiler or flooding shuts down the burner. Relight after a shutdown or save reload.

The burner takes normalized DefaultDemand or an optional fully qualified DemandPort. It limits output by MaxKW, FeedPerSecond, available fuel, MaxBurnPerSecond, supplied air and Efficiency. ForcedAirKgPerSecond adds air to the native draft. FlameC sets the temperature target at full heat. Useful watts feed the native firebox heat port after the coal calculation. Coal and auxiliary fuel can contribute simultaneously. For an oil-only build, leave the native coal feed empty. These are gameplay calculations, with no detailed fuel chemistry, mixing or exhaust simulation.

Engines configures the three B99 diesel classes and native coal. DieselPriority lists alternate custom tank IDs. Fallback defaults to true for original diesel. DieselProfile optionally assigns a custom performance profile to the original diesel supply. Use CompressionC for the estimated temperature rise over the engine temperature, ReferenceMJ for baseline energy per game unit, and MaxPowerRatio for the boost ceiling. The diesel adapter uses DV's governor and consumption demand with an energy conversion and a fuel feed cap. It scales positive output or the direct engine power curve. It does not compute cylinder pressure or guarantee a proportional increase at the wheels. AirKgPerUnit is used by the burner and native coal adapter. Diesel uses the game's own air model.

CoalProfile retunes the native coal heat yield against B99's 32 MJ/kg baseline. CoalIgniterC sets the ignition source. DV still handles shoveling, coal depletion and draft. A heat-rate cap discards excess heat and does not refund coal. Native profile fields change performance for the specified livery, leaving the stock supply price and access rules in place. For separately priced grades use the shared terminal API above or a separate custom tank and stop with Burner or DieselPriority.

### C# integration

Reference BetterFuelsApi.dll, the B99 game assemblies and Unity Mod Manager. Add "Requirements": ["BetterFuelsApi-0.2.1"] to the dependent mod's Info.json. Use namespace BetterFuelsApi and register on the Unity main thread before the world loads. The source kit includes a compile-checked SampleMod.cs.

- Api.RegisterFuel, RegisterTank, RegisterStop, RegisterEngine and RegisterBurner accept the same definitions as JSON. Register once. Api.RegisterStop accepts an optional asset directory.
- Api.RegisterModel(id, factory) creates equipment. Api.StopCreated receives the final context. Api.Delivered reports successful custom deliveries. Api.RegisterLicense(id, predicate) takes the bare ID without custom:.
- Api.GetTank(car, id) returns a configured tank or null. Api.AttachTank(car, id, capacity, initial) supports runtime vehicles. Api.Consume returns the amount actually withdrawn. Tank exposes Amount, Free, Capacity, EnergyMJ and MassKg. Api.StockEnergyMJ supports dv.diesel and dv.coal.
- Use one Burner per custom chamber. Step(tank, seconds, chamberC, airKgPerSecond, maxFeedPerSecond, requestedKW, applianceEfficiency) consumes fuel and returns Units, ChemicalMJ, UsefulMJ, WasteMJ, PowerKW and AirKg. Call once per simulation tick. Avoid adding a second automatic burner for the same demand.
- Api.GetBurner(car) exposes Demand, SelectedFuel, ActiveFuel, Last, Ignite and Stop. Set SelectedFuel to a listed grade or null for priority order. A configured DemandPort takes precedence over Demand. Electric and inert tanks can be consumed directly by independent controllers.
