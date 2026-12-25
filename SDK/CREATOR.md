# Fuels: guide for modders

## Register from your mod

Add ServiceAPI to your UMM dependencies. To put new service stops on tracks, see [STOPS.md](STOPS.md). Register your content on the Unity main thread after the API loads and before the world loads. Until a mod registers a fuel, the game's fuels are left alone. The only JSON loaded by itself is BetterFuels.json from Custom Car Loader car mods (see below) and ServiceTerminals.json with service stops.

```json
"Requirements": ["ServiceAPI-0.3.0"]
```

Call the C# methods directly as shown in SampleMod.cs or explicitly pass your mod's definitions as a JSON string. The following example goes inside the dependent mod's Load method. Include PumpExample.cs in that project to provide the model factory. Place your edited S040-Oil.json next to your own mod DLL.

```csharp
CustomFuelExample.PumpExample.Register();
string file = System.IO.Path.Combine(mod.Path, "S040-Oil.json");
ServiceAPI.Api.RegisterDefinitions(System.IO.File.ReadAllText(file), mod.Path);
```

The caller controls the file path and whether JSON is used at all. The second argument is required when a definition references an AssetBundle. Register model factories before their stops. Use the real livery ID and check the example coordinates in a sandbox. The SDK does not ship a vehicle or a prefab bundle.

For debugging, call Api.GetServicePointReport() once from a loaded world to obtain nearby livery IDs, license IDs, loaded donor paths, trigger pivots and orientations. This returns text to your mod without opening a window or writing a file. Api.GetStopStatus(id) returns the current placement status. Avoid querying the full report every frame.

## Custom Car Loader cars (0.3.0)

A Custom Car Loader (CCL) car mod is usually only a ccl_bundle with no code, so it cannot call the API. Put a file named BetterFuels.json in the car mod's folder, next to ccl_bundle, and add ServiceAPI to the car mod's Info.json requirements. When CCL is installed, ServiceAPI loads that file once CCL has loaded the mod's cars. Nothing is scanned when CCL is not installed. Other mods should keep calling Api.RegisterDefinitions.

The file uses the normal definition format below, with two additions for Liveries in Tanks, Engines, Burners and Feeds:

- Leave Liveries out, or give an empty list, to cover every livery CCL loaded from that mod.
- A CCL car id in Liveries stands for all of that car's liveries. Livery ids, including native ones, are used as written.

Feeds is the car's own say in how it is filled. It beats whatever the fuel's mod chose, including FuelFeedSetup overrides:

```json
"Feeds": [
  {"Group":"example.fueloil", "Feed":"LeverOnly"},
  {"Group":"dv.diesel", "Feed":"LeverOnly", "Liveries":["MyShunter"]}
]
```

Name one Fuel, or a Group for all of its fuels; a rule for the fuel beats a rule for its group. Native groups (dv.diesel, dv.coal, dv.water, dv.oil, dv.sand, dv.charge) work too, so a car with no fuel cap can still fill at the original diesel terminal. Feed is Hose, Spout, LeverOnly or Terminal; see "Hose, spout or lever". To keep the hose, give the car CCL's DE2 fuel cap (or BE2 charge port); for a spout, a LocoResourceReceiverProxy of the tower's resource. A car mod with code can call Api.RegisterFeed with a FuelFeedSetup function instead.

SDK/Examples/CCL/BetterFuels.json gives a fuel-oil tank to every livery in the mod, and a burner and lever-only filling to one car. Asset paths (Stop bundles, sounds) are relative to the car mod's folder. A broken file is reported in the UMM log under the car mod's id and nothing from it is registered.

CCL cars built on native engine types (diesel-electric, diesel-hydraulic, diesel-mechanical, steam) already take native-group grades, so they get yard grades, engine sound and the selector knob without a BetterFuels.json. Add one only for custom tanks, burners, engine settings or new fuels.

## Definition format

Use a JSON object containing any combination of Groups, Fuels, Tanks, Feeds, Stops, Burners and Engines arrays. The SDK examples are inputs for a dependent mod, except CCL/BetterFuels.json, which belongs in a CCL car mod's folder. Give every fuel and stop a unique, stable ID of up to 96 letters, numbers, dots, underscores or hyphens, beginning with a letter or number. The dv. prefix belongs to the game. ID matching is case sensitive. Unknown JSON properties reject the pack. Check the UMM log before loading a career.

### Fuel groups and fuel types (0.3.0)

Every fuel belongs to a FuelGroup, and every fuel is a FuelGroup.FuelType. `Fuel` is the same class under its older name, so existing code and JSON keep working.

| Group class | ID | Kind | Game resource |
| --- | --- | --- | --- |
| DieselGroup | dv.diesel | combustible | Fuel |
| CoalGroup | dv.coal | combustible | Coal |
| OilGroup | dv.oil | inert | Oil |
| ChargeGroup | dv.charge | electric | ElectricCharge |
| WaterGroup | dv.water | inert | Water |
| SandGroup | dv.sand | inert | Sand |
| CustomGroup | anything else | chosen | none: gets its own cabinet |

Core structure is fixed. A group's Id, Kind and Slot never change, and a type's Id, Group, Kind and Circuit are locked when it registers. Every type in a group has the group's kind. A type that leaves Kind or Unit empty takes the group's.

Everything else can be changed by any mod at any time:

- Group settings, validated on assignment: DisplayName, DefaultUnit, ReferenceMJ (standard energy per unit), CabinetTemplate, EngineSoundPorts, PitchPerQuality, VolumePerQuality, Icon and Drainable. The built-in groups are changeable too, for example `Api.GetGroup("dv.diesel").PitchPerQuality=.6f;`.
- Group hooks, overridden in a subclass of CustomGroup: Quote (unit price from the terminal's standard price), Quality, EngineSoundEffect, Label (terminal text), Sells (which yards stock a type) and Validate (extra rules; return a reason to refuse a type). Register the subclass with Api.RegisterFuelGroup before its fuels.
- Type fields: everything in the table below except the core four. Before registration set them directly. Afterwards call `fuel.Change(f => { f.Price = 4; f.TerminalYards = new[]{"HB"}; })`: the result is validated as at registration, rolled back on failure, and announced through Api.FuelChanged.
- Type hooks, overridden in a subclass of FuelType for one fuel: Quote, Quality, EngineSoundEffect and Label. By default they ask the group.

```csharp
public sealed class FuelOil : CustomGroup
{
    public FuelOil() : base("example.fueloil","combustible")
    { DisplayName="Fuel oil"; ReferenceMJ=40; CabinetTemplate=DV.ThingTypes.ResourceType.Fuel; }
    // Heavy grades are sold only at the harbour, whatever their TerminalYards say.
    public override bool Sells(FuelType f,string yard) => base.Sells(f,yard) && (f.Efficiency>.92f || yard=="HB");
}
Api.RegisterFuelGroup(new FuelOil());
Api.RegisterFuel(new FuelGroup.FuelType{ Id="example.fueloil.light", Name="FUEL OIL", Group="example.fueloil",
    Price=1.2f, MJPerUnit=40, TerminalYards=new[]{"HB","MF"} });
```

In JSON a Groups array declares new groups: `{"Id":"example.fueloil","Kind":"combustible"}`. A group nobody registers is created as a CustomGroup by its first fuel, with that fuel's kind. Api.GetGroup(id), Api.FuelGroups and FuelType.GroupInfo read them.

### Fuel properties

| Field | Meaning |
| --- | --- |
| Id, Name, Unit | Registry ID (fixed after registration), short terminal label and unit, for example L or kg. Unit defaults to the group's. |
| Group | Optional shared terminal group ID |
| Circuit | Optional reservoir ID for a separate inert liquid at a native oil module |
| ServiceLife | Relative useful service per litre, default 1 |
| StockPriceFactor | Optional positive native price multiplier. If omitted the grade uses Price. |
| Kind | The group's kind, or combustible without a group. electric and inert bypass combustion. Fixed after registration. |
| Price | Positive money per unit, before stop adjustments |
| KgPerUnit | Mass added per stored unit when DV recalculates resource mass |
| MJPerUnit | Stored chemical energy per unit. Required for combustible grades. For electric resources this is stored energy only. |
| IgnitionC, SustainC | Minimum chamber temperature for ignition and continued burning in degrees Celsius. Defaults are 250 and 150. Set both for low-temperature fuels. |
| Efficiency | Fraction from above zero to one, applied before the equipment's efficiency |
| MaxBurnPerSecond | Maximum fuel units per second. Default 1. |
| AirKgPerUnit | Air requirement in kg per unit. Zero disables the air limit in the generic burner. |
| PowerRatio | Diesel output multiplier at a corresponding consumption cost, capped by the engine. Default 1. |
| Licenses | Optional purchase rules |
| Icon | Icon on top of the terminal while the fuel is selected: a game icon, a .png or .jpg in the asset folder, or a registered ID. Without one, the group's Icon. See [STOPS.md](STOPS.md#the-icon-on-top). |

The example grades use fictional game balancing. For the S040 example the useful heat per litre is 35 × 0.86 × 0.78 = 23.478 MJ for standard oil and 39 × 0.95 × 0.78 = 28.899 MJ for premium. At 1,100 kW this works out to about 169 and 137 L/h respectively. At maximum flow with enough air, the burner can deliver about 1,409 and 2,200 kW. The second figure is capped by the appliance. Boiler and drivetrain limits still apply.

### Tank contents (0.3.0)

`Api.SetContents(car, "dv.diesel", .4f, "example.diesel")` sets how full a vehicle's own tank is, 0 to 1, and optionally which grade is in it. By default the fee tracker takes the new level as the level the vehicle came with, so the player is neither charged nor credited; pass settleFees false to count it as use. It returns false when the vehicle has no such tank. `Api.GetContents(car, group)` reads the share, or null.

### Fill and drain sounds in 0.3.0

```json
{"Id":"example.diesel","Name":"ECO 20","Group":"dv.diesel","Unit":"L","Price":3,"MJPerUnit":34.56,
 "Sounds":{"Fill":"sounds/eco-fill.ogg","Drain":"sounds/eco-drain.ogg","Volume":0.8}}
```

- Fill loops at the terminal's outlet or hose while that grade flows in, and silences the native flow sound until it stops. Drain loops while the grade is drained at a terminal. Either entry may be left out.
- A reference is either a clip ID registered with Api.RegisterSound(id, clip), or an .ogg or .wav path inside the asset folder passed to RegisterDefinitions. Files load in the background as soon as the fuel is registered. Until a file is ready the game's own sound plays. Missing or unreadable files are logged once.
- Volume runs from 0 to 2. Sounds are 3D, audible to about 40 m, and use the terminal's mixer group.

### Yard grades and the selector knob (0.3.0)

Register a native group and an explicit TerminalYards array before world load.

```csharp
Api.RegisterFuel(new Fuel {
    Id="example.diesel", Name="ECO 20", Group="dv.diesel",
    Unit="L", Price=3f, StockPriceFactor=.94f, MJPerUnit=34.56f,
    TerminalYards=new[]{"SM","CW"}
});
Api.EnableDraining();
```

- A non-null TerminalYards limits the grade to terminals at those yards. An empty list puts it nowhere. Omitting the field keeps the shared-grade behavior. Fuel.OfferedAt(yard) and SharedTerminal.Yard (the nearest station yard) tell you where it is sold. SharedTerminal.Choices lists the standard resource first, then the yard grades, and TrySelect switches between them.
- Since 0.3.0 a yard grade is sold from the original terminal and its hose. The first time a terminal with at least one yard grade loads, the runtime copies the service point's PitStop.selectorKnob, mounts it directly to the right of the smallest mesh around the terminal's lever pivot, level with its centre, and spawns its control. Each notch selects the next or previous choice and skips any that TrySelect rejects, such as a missing license. If nothing is selectable it plays the error sound and shows the reason on the status line. Switching is blocked while an order is pending.
- Api.RegisterStock(available, sold) lets one mod put yard grades on a limited stock. available(yard, fuelId) returns the units on hand or null for unlimited. The lever stops at the stock left, checkout rejects an order above it, and the status line shows OUT OF STOCK when it is empty. sold(yard, fuelId, units) runs after each paid delivery of that grade. Api.GetStock and SharedTerminal.Stock read the current value. Only one provider can register.
- A selected yard grade keeps the 0.2.3 checks: the quoted price, the vehicle in the pit, capacity and license. The UMM log records each knob added and any placement failure. No game assets are shipped. The 0.2.3/0.2.4 cabinet copies and row layout were removed. SharedTerminal.Dedicated is now always false for game terminals.
- Draining is opt-in. The game stops a reversed lever once the order is back to nothing. With draining enabled, holding it there empties the tank live for as long as it is held. Nothing is ordered, paid or refunded. EnableDraining takes DrainOptions (Enabled, RatePerSecond, PauseSeconds) and can be called again to change them. FuelGroup.Drainable turns it on or off for a group; water and sand are off by default. The UMM log records each drain, and why a reversed lever did nothing. A drain uses physical units. When Api.IsDraining is true, custom resource consumption patches should skip energy or service-life conversions.
- The knob also works with no vehicle in the pit: the label follows it, and the price appears when a vehicle arrives. A choice made that way, or for one vehicle, is kept for the next vehicle only if it can take it. When the knob cannot move, the reason stays on the status line for four seconds and the UMM log lists the choices it tried.
- FuelGroup.StandardName relabels a native group's standard resource on its terminals, for example "DIESEL B7". SteamStandardName replaces it while a steam locomotive (Api.IsSteam: a car with a Firebox) is selected, for example "STEAM CYLINDER OIL". FuelType.ForEngine ("Steam", "Diesel" or null) limits a grade to one kind of locomotive; FuelType.RefuseFor(car) gives the reason, and the knob, checkout and the debug panel all apply it.
- Once a mod registers a fluid circuit, each service point with an oil terminal gets a tank selector, one bay right of the car selector, and the terminals make room. Stops built with the comms radio or from a definition have it as a part of their own. Api.Terminals.FluidSelector turns it off. Nothing else in the row changes unless a mod sets Api.StopLayout, which can reorder and space the terminals and place the pumps: see Layout in [STOPS.md](STOPS.md). Yards are laid out when the player comes within 150 m.
- Shared group and circuit support remains available. The API provides registration and checkout. Native blend behavior belongs to the consuming mod. SharedTerminal.Native indicates a native resource route. Use separate terminal IDs for the two destinations of a dual-purpose oil.

### Sand grades (0.3.0)

Sand works like diesel and oil: give a fuel the group `dv.sand` and TerminalYards, and it is sold from the original sand terminal with the selector knob, its own name, price, license, icon and stock. Kind and unit come from the group (inert, kg). See [Examples/Sand-Grades.json](Examples/Sand-Grades.json).

`SandEffect` says what the grade does under the wheels. Leave it or either value out to match the game's sand.

| Field | Range | Meaning |
| --- | --- | --- |
| Grip | 0 to 2 | Grip the sander adds. The game's sander multiplies grip by up to its own maximum (1.5 unless the vehicle sets another), so Grip 1.3 makes that 1.65 and Grip 0 makes sanding useless |
| Use | 0.1 to 4 | Sand used at the same sander setting. 2 empties the sandbox twice as fast |

The vehicle remembers which sand it holds and how much of the contents it is, and saves both. The effect scales with that share, so topping up with another sand fades it. `Api.GetSand(car)` returns the grade, its share and the grip and use acting now. Rain, slopes and everything else that affects grip work as in the game. Vehicles without a sander, or whose sandbox is on another vehicle, keep the game's behaviour.

### New groups get their own cabinet (0.3.0)

A grade whose Group is not a dv.* group has no original terminal to share. Give it TerminalYards and every yard on that list gets one cabinet for the whole group, for example fuel oil:

```csharp
Api.RegisterFuel(new Fuel {
    Id="example.fueloil.light", Name="FUEL OIL", Group="example.fueloil", Cabinet="Fuel",
    Unit="L", Price=1.2f, MJPerUnit=40f, TerminalYards=new[]{"HB","MF","GF"}
});
Api.RegisterFuel(new Fuel {
    Id="example.fueloil.heavy", Name="BUNKER C", Group="example.fueloil", Cabinet="Fuel",
    Unit="L", Price=.8f, MJPerUnit=41.5f, Efficiency=.9f, TerminalYards=new[]{"HB"}
});
Api.RegisterTank(new TankSpec{ Fuel="example.fueloil.light", Liveries=new[]{"MyOilBurner"}, Capacity=8000 });
Api.RegisterTank(new TankSpec{ Fuel="example.fueloil.heavy", Liveries=new[]{"MyOilBurner"}, Capacity=8000 });
```

- The cabinet is a copy of an original terminal at that service point: the one for Cabinet (Fuel, Oil, Coal, Water, Sand or ElectricCharge, from the group's first grade by ID), else the oil terminal, else any. Without Cabinet, electric fuels copy the charging terminal and everything else copies the diesel terminal.
- It stands at the end of the terminal row away from the register, clear of the diesel pump. Each further new group at that yard goes beyond the last. Nothing else at the service point moves.
- It uses the service point's vehicle selector and register and fills the vehicle's tank for the selected grade (RegisterTank or AttachTank). Its equipment follows FuelFeedSetup, below.
- With two or more grades of the group at a yard the cabinet gets the same selector knob as the original terminals. Its first position is the group's first grade by ID. Grades the vehicle has no tank for are skipped.
- RegisterStock, licenses and draining apply to these grades as to any other yard grade. The UMM log records each cabinet added and any reason one could not be placed.
- These cabinets are not copied into the templates of custom stops.

### Hose, spout or lever (0.3.0)

A new fuel needs a real connection to the vehicle unless you say otherwise. FuelFeedSetup decides, per fuel and per vehicle:

| FuelFeed | Filling needs | Cabinet equipment |
|---|---|---|
| Hose | The hose plugged into the vehicle | Its own outlet: a copy of the game's diesel pump, or charging box for electric fuels |
| Spout | The vehicle's hatch under the spout | Stands at the yard's coal or water tower and shares its spout |
| LeverOnly | Nothing | None |
| Terminal | Whatever the terminal already has | None added |

- New groups default to Hose, or Spout when the unit is kg or t. Native groups default to Terminal, so grades of diesel, coal, oil and the rest behave as before.
- Override FuelFeedSetup on a FuelType or a FuelGroup subclass, or set Feed on either, in code or JSON (`"Feed":"LeverOnly"`). The type's own answer comes first, then its group's. car is null while a cabinet is being placed; return the general answer then.
- Vehicles have the last word: Api.RegisterFeed, or Feeds in a definition pack, sets it per livery. Api.GetFuelFeed(id, car) returns the result.
- Every fuel type has its own terminal and its own hose. Two new groups can share one by giving both the same Hose ID, in code or JSON (`"Hose":"example.heavyoil"`). A spout fuel uses the yard's coal or water tower.
- Setting Feed to Hose on dv.oil, or another native group the game gives no hose, puts an outlet of its own beside each of its terminals, and the terminals to the right make room. Vehicles with no socket, such as steam locomotives, keep using the lever alone.
- Give a group's grades the same feed and hose. The first grade by ID places the cabinet: a Spout group goes to the coal tower (kg, t or Cabinet Coal) or the water tower (others). In a yard without that tower the cabinet stands at the main service point and reads NO SPOUT HERE for vehicles that need one.
- A hose fits vehicles with a PlugSocket for the diesel hose (every native diesel) or the charging cable. A spout needs a LocoResourceReceiver of the tower's resource. A vehicle that holds the fuel but has no matching part reads NO FILLER, can't be filled, and is named in the UMM log with what to add.
- Custom stops are unchanged: Equipment says how they connect. A vehicle's own Feeds rule still applies to them.

```csharp
sealed class Biogas : FuelGroup.FuelType
{
    public override FuelFeed FuelFeedSetup(TrainCar car) => FuelFeed.LeverOnly;
}
```

### Engine sound (0.3.0)

The fuel a vehicle is burning changes its engine sound. This is automatic for every combustible fuel:

- Quality q is energy per unit times Efficiency over the standard fuel (36 MJ/L diesel, 32 MJ/kg coal; 1 for other groups), times PowerRatio. Engine pitch is multiplied by 1 + 0.4(q − 1) and engine volume by 1 − 0.8(q − 1), with q − 1 limited to ±0.4. A weaker fuel sounds deeper and louder, a stronger one a little higher and smoother.
- For native diesel and coal the runtime records which grade each paid delivery put in the tank and its share of the contents. The effect is scaled by that share, so topping up with standard fuel fades it out. The record is saved with the car. A steam locomotive uses the coal in a coupled tender. A custom tank with fuel in it takes priority, at full strength.
- Engine layers are the car's LayeredAudioPortReader sounds on these B99 ports, taken from the game's loco audio prefabs:

| Port | Game sound objects | Sound |
| --- | --- | --- |
| de.RPM_NORMALIZED | Engine_Layered, EnginePiston_Layered, Engine_Idle, Engine_Throttling | Diesel engine note, follows RPM |
| de.FUEL_CONSUMPTION_NORMALIZED | EnginePiston_Layered, Engine_Throttling | Diesel combustion under load |
| firebox.COMBUSTION_RATE_NORMALIZED | Fire_Layered | Steam firebox roar |
| exhaust.AIR_FLOW | WindFirebox_Layered | Draft through the firebox |

  Other ports in the game are left alone, including de.IGNITION_IN_PROGRESS (starter), de.RETARDER_BRAKE_EFFECT (engine brake), tm.* (traction motors), fluidCoupler.* (hydraulic transmission), compressor.*, horn.*, bell.*, exhaust.WHISTLE_FLOW_NORMALIZED, boiler.*, steamEngine.* (mechanism, steam chest, cylinder cocks), lubricator.*, oilingPoints.*, sander.*, dynamo.* and cabFan.*. Pitch goes through each layer's start pitch and volume through its master volume, so the game's own curves and smoothing stay in place.

Override per fuel:

```json
"EngineSound":{"Pitch":0.92,"Volume":1.15,"Loop":"sounds/knock.ogg","LoopVolume":0.6,"Ports":["RPM"]}
```

- Pitch (0.5 to 2) and Volume (0 to 2) replace the automatic values. Set both to 1 for no change.
- Loop adds one extra loop per vehicle (a clip ID or an .ogg or .wav path in the asset folder) that follows the loudness of the engine layers and rises in pitch with engine load.
- Ports replaces the list of engine ports for this fuel. Give full port IDs, or end an entry with a dot ("de.") to take every port of that component. A fuel for a custom engine can list its own ports.
- Api.SetAutomaticEngineSounds(false) turns the automatic values off for all fuels. Explicit values still apply. Api.GetEngineSoundEffect(fuel) returns the multipliers at full strength.

### Renaming a fuel

Api.RegisterFuelAlias("old.id","new.id") lets saves and other mods that still name a fuel by its old ID find it under the new one. GetFuel follows the alias. Register aliases after the fuel itself.

### Engine effects (0.3.0)

Combustible fuels change how the game's own engines run. Every native diesel (DE2, DE6, DH4, DM1U, DM3) and every firebox (S060, S282) is covered, along with Custom Car Loader cars built on the same engine types. The effect follows the grade in the tank and its share of the contents, like engine sound, so topping up with standard fuel fades it.

| Effect | Diesel | Steam |
| --- | --- | --- |
| Power | Scales the engine's power curve | Folded into heat per kg |
| Consumption | Scales fuel injection, so fuel use at the same throttle | Folded into heat per kg (heat × Power ÷ Consumption) |
| Wear | Scales the engine damage the game generates (running wear, overheating, lack of oil, overrevving) | Not used |
| Heat | Scales the engine's heat output | Not used |
| Starting | Divides the cranking speed at which the engine catches. Above 1 starts sooner | Not used |
| Emissions | Scales the environmental charge for fuel burned | Scales the environmental charge and chimney smoke |

The automatic values come from the group, with quality q from Quality() and k = q − 1 limited to ±0.5:

- Power = 1 + PowerPerQuality·k (default 0.5)
- Consumption = Power ÷ (MJPerUnit × Efficiency ÷ ReferenceMJ), so useful energy per unit sets how much is burned for that power
- Wear = 1 − WearPerQuality·k (default 1)
- Heat = 1 − HeatPerQuality·k (default 0.5)
- Emissions = 1 − EmissionsPerQuality·k (default 1)
- Starting = ReferenceIgnitionC ÷ IgnitionC (diesel 250 °C; coal 0, which turns it off)

A diesel grade of 43.2 MJ/L therefore gives 110% power, 92% fuel use, 80% wear, 90% heat and 80% emissions. Change the group settings, or override `FuelGroup.EngineEffects(fuel)`, to change every type in a group.

A type can replace any value with `Effects`. Leave a value out to keep the automatic one:

```json
{"Id":"pd.cleanDiesel","Group":"dv.diesel","Name":"CLEAN","Price":1.3,"MJPerUnit":36,"Effects":{"Wear":0.85,"Emissions":0.4}}
```

- Ranges: Power 0.25 to 3, Consumption 0.25 to 4, Wear 0 to 5, Heat 0.25 to 3, Starting 0.25 to 4, Emissions 0 to 5.
- Api.GetEngineEffects(fuel) returns a type's values at full strength. Api.GetEngineEffects(car) returns what acts on a vehicle now. Api.SetAutomaticEngineEffects(false) turns the automatic values off for all fuels; explicit values still apply.
- Engines registered with an EngineSpec take power and fuel use from their own tanks as before. Wear, heat, starting and emissions still apply to them.
- Changes last one simulation tick and the engine's stock values are restored after it, so saves and other mods see the original settings.

### Service fluids in 0.2.2

Use the existing oil module with `Group="dv.oil"`, `Kind="inert"`, `Unit="L"` and zero energy. Leave Circuit null to use the native engine oil supply. A dedicated circuit redirects the native module's level, capacity and paid delivery. The vehicle must have a reservoir for that circuit. ServiceLife defaults to one and accepts 0.1 through 4. Life is a consumption multiplier denominator independent of energy and ignition. The host mod decides how to apply it.

**Request a preferred setup for a locomotive**

```csharp
Api.RegisterOilMode("YOUR_LIVERY_ID", OilSupplyMode.Auto);
```

Register once before the world loads. Use Shared for a single oil supply, Separate for an independent hydraulic reservoir or Auto for fallback to engine oil. Api.GetOilMode(id) returns a nullable preference. This registration is data only. Better Fuels 0.2.2 reads it during initialization for hydraulic transmissions. Its ByLivery setting overrides a mod preference. A different vehicle simulator can read the same preference and implement its own supply routing.

**Add a circuit from a mod**

```csharp
// Keep this dictionary for the lifetime of the mod and clear entries on car recycling.
var reservoirs = new System.Runtime.CompilerServices.ConditionalWeakTable<TrainCar, FluidReservoir>();
Api.RegisterFluidCircuit("example.hyd", car => {
    if (!car.carLivery || car.carLivery.id != "YOUR_LIVERY_ID") return null;
    return reservoirs.GetValue(car, _ => new FluidReservoir("example.hyd", 40, 20));
});
Api.RegisterFuel(new Fuel {
    Id="example.hv", Name="HV HYD", Unit="L", Kind="inert",
    Group="dv.oil", Circuit="example.hyd", Price=1, StockPriceFactor=1.25f,
    ServiceLife=1.2f, MJPerUnit=0
});
```

- The resolver returns the same reservoir per car and circuit or null for unsupported cars. It runs on the main thread. Choose a unique circuit name. To supply another hydraulic oil for Better Fuels, use its existing vfg.hydraulics circuit ID and let the add-on own the resolver.
- For native modules, use terminal.Supports(id) to filter choices and terminal.TrySelect(id, out reason) to check the order and licenses. terminal.SelectedCircuit is null for native contents. No stock oil is credited during a dedicated delivery. The API validates car identity, capacity, price and license before payment. A paid row can be applied only once within checkout.
- Api.GetFluidReservoir(car, id) returns the resolved reservoir. Read Amount, Free, Capacity, Circuit and ServiceLife. TryFill rejects an incompatible grade or overfill. Consume takes physical litres and returns the quantity drawn. For standard-equivalent demand divide by ServiceLife once. The reservoir blends incoming service life by volume. The owning mod persists Save() and Restore(JObject) alongside the simulation component and is responsible for any mass effect.
- For one fluid usable in either tank, register two IDs with the same properties and price, one with a circuit and one without. The add-on generates that pair with OilFor set to Both. An individual transaction always targets one supply. Selecting a different destination requires an empty module basket.

### Sharing a terminal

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
- Native containers store ordinary game units. The consuming mod owns grade-specific behavior and persistence. See BetterFuels/src/Blend.cs and CoalFlow.cs for a complete example. Installing the API by itself exposes no selector.

### License rules

```json
"Licenses": {
  "All": ["job:Hazmat1"],
  "Any": ["general:S060", "general:SH282"]
}
```

This requires Hazmat 1 and either steam license. Each new stop also honors the native Manual Service requirement. Fuel and stop rules apply together. Empty lists impose no extra condition. Use the IDs returned by Api.GetServicePointReport(). Licenses that mods add to the game, such as those made with DV Custom Licenses, work the same way: use the Identifier from their license.json, spaces included (`"general:JNR D51"`). The terminal shows the name of the license it needs. For an external permission use custom:company.permit and register a C# ownership check. Unknown requirements stay locked. No license is purchased or granted by ServiceAPI.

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
- Icon changes the icon on top of the terminal. Without one, the fuel's is used.
- Rate is units per second. Zero uses DV's 15 percent of capacity per second. Price overrides the fuel or native price. PriceMultiplier scales that result. Licenses applies to the new target slot.
- Equipment can be stock, platform, ray or plug. Stock preserves original hardware. Platform relies on the native vehicle selection and trigger. Ray and plug use a model with the appropriate attachment below. The green selector, valve, indicators, register and receipt flow remain native.
- Hide is an array of exact child paths relative to the cloned station root from Api.GetServicePointReport(). Use it to hide leftover scenery or disconnected tower meshes. Do not hide control components, supporting parents or trigger colliders. Some layouts share building meshes with the donor. Inspect the clone before release.
- The API copies a complete service point from the scene. A donor with shared controls outside the isolated hierarchy, another register or a full station controller inside the same root can be rejected. No imitation terminal is substituted.

### Models

Use Factory with a registered C# key, or Bundle and Prefab together. The SDK example factory example.pump uses a scripted column, delivery arm, Flow indicator and Outlet transform. ModelOffset and ModelRotation are local XYZ and Euler angles relative to the trigger pivot. Scale is uniform. FlowObject is a path relative to the model root, activated while filling. A C# factory may register other animations through Terminal.FillStarted, FillStopped, DrainStarted and DrainStopped.

1. Build the model at metre scale in a Unity version compatible with the game. Use shaders supported by DV. Put an empty transform at the spout pointing local positive Z toward the receiver. Build a Windows x64 AssetBundle. The source kit includes SDK/BuildServiceAPIBundle.cs for the Editor folder.
2. Put the bundle under the asset directory passed by your mod. Set Bundle to the relative filename and Prefab to the asset name returned by Unity, including the assets/ path. The example uses pellets.bundle and assets/pellets/tower.prefab. No model bundle is included.
3. For ray use RayOrigin and RayLength. The outlet uses DV's native laser target layer, LocoResourceReceiver tag and matching template ResourceType. Set the car's receiver accordingly. For plug provide a fully configured DV PluggableObject, matching PlugSocket and SocketTag. A mesh alone has no grabbing or rope behavior. Use a C# factory to assemble game-specific components when importing a plain prefab.
4. For a custom action, build the model below context.Mount and assign context.Interlock. Return null to allow flow or a short status message to block it. This is evaluated for the selected car and at checkout. Keep it quick and free of side effects.

### Simulation adapters

Burners binds the first native Firebox on each listed livery, optionally restricted by FireboxId. Priority lists custom tank IDs in order. The adapter tries the first available combustible grade. An unignitable chosen grade needs more heat or another selection. Use the native ignition and extinguish controls or Api.GetBurner(car).Ignite() and Stop(). Ignition supplies PilotC for one tick. A dry tank, failed ignition, loss of air, zero demand, broken boiler or flooding shuts down the burner. Relight after a shutdown or save reload.

The burner takes normalized DefaultDemand or an optional fully qualified DemandPort. It limits output by MaxKW, FeedPerSecond, available fuel, MaxBurnPerSecond, supplied air and Efficiency. ForcedAirKgPerSecond adds air to the native draft. FlameC sets the temperature target at full heat. Useful watts feed the native firebox heat port after the coal calculation. Coal and auxiliary fuel can contribute simultaneously. For an oil-only build, leave the native coal feed empty. These are gameplay calculations, with no detailed fuel chemistry, mixing or exhaust simulation.

Engines configures the three B99 diesel classes and native coal. DieselPriority lists alternate custom tank IDs. Fallback defaults to true for original diesel. DieselProfile optionally assigns a custom performance profile to the original diesel supply. Use CompressionC for the estimated temperature rise over the engine temperature, ReferenceMJ for baseline energy per game unit, and MaxPowerRatio for the boost ceiling. The diesel adapter uses DV's governor and consumption demand with an energy conversion and a fuel feed cap. It scales positive output or the direct engine power curve. It does not compute cylinder pressure or guarantee a proportional increase at the wheels. AirKgPerUnit is used by the burner and native coal adapter. Diesel uses the game's own air model.

CoalProfile retunes the native coal heat yield against B99's 32 MJ/kg baseline. CoalIgniterC sets the ignition source. DV still handles shoveling, coal depletion and draft. A heat-rate cap discards excess heat and does not refund coal. Native profile fields change performance for the specified livery, leaving the stock supply price and access rules in place. For separately priced grades use the shared terminal API above or a separate custom tank and stop with Burner or DieselPriority.

### C# integration

Reference ServiceAPI.dll, the B99 game assemblies and Unity Mod Manager. Add "Requirements": ["ServiceAPI-0.3.0"] to the dependent mod's Info.json. Use namespace ServiceAPI and register on the Unity main thread before the world loads. The source kit includes a compile-checked SampleMod.cs.

- Api.RegisterFuel, RegisterTank, RegisterStop, RegisterEngine and RegisterBurner accept the same definitions as JSON. Register once. Api.RegisterStop accepts an optional asset directory.
- Api.RegisterModel(id, factory) creates equipment. Api.StopCreated receives the final context. Api.Delivered reports successful custom deliveries. Api.RegisterLicense(id, predicate, name) takes the bare ID without custom:, and optionally the name to show.
- Api.GetTank(car, id) returns a configured tank or null. Api.AttachTank(car, id, capacity, initial) supports runtime vehicles. Api.Consume returns the amount actually withdrawn. Tank exposes Amount, Free, Capacity, EnergyMJ and MassKg. Api.StockEnergyMJ supports dv.diesel and dv.coal.
- Use one Burner per custom chamber. Step(tank, seconds, chamberC, airKgPerSecond, maxFeedPerSecond, requestedKW, applianceEfficiency) consumes fuel and returns Units, ChemicalMJ, UsefulMJ, WasteMJ, PowerKW and AirKg. Call once per simulation tick. Avoid adding a second automatic burner for the same demand.
- Api.GetBurner(car) exposes Demand, SelectedFuel, ActiveFuel, Last, Ignite and Stop. Set SelectedFuel to a listed grade or null for priority order. A configured DemandPort takes precedence over Demand. Electric and inert tanks can be consumed directly by independent controllers.
