# BetterFuelsApi 0.3.0 • developer SDK

Targeted at Derail Valley Build 99, .NET Framework 4.8 and Unity Mod Manager. The runtime consists of Info.json and BetterFuelsApi.dll. It requires Service Terminal API 0.1.0. Only install the UMM archive in the game. Keep the SDK in your development workspace.

Reference Mod/BetterFuelsApi.dll with Copy Local disabled. Read SDK/CREATOR.md for registration and asset conventions. The SDK includes SampleMod.cs, PumpExample.cs, BuildBetterFuelsApiBundle.cs and six JSON examples. The Unity Editor script belongs in Assets/Editor. Only a dependent mod can register definitions, or a Custom Car Loader car mod through its BetterFuels.json. No content is loaded from the API's own directory.

## Changes in 0.3.0

Grades with TerminalYards no longer get a cabinet each. They share the original terminal and hose. A selector knob, made by Service Terminal API from the service point's own vehicle selector, is added directly to the right of the terminal's lever pivot block. It steps through the standard resource and the grades offered at that yard. The 0.2.4 row layout is gone, so nothing at the service point moves for a grade. Api.RegisterStock lets one mod limit yard grades to a stock it manages. A fuel in a new group (not dv.*) with TerminalYards gets one cabinet per group at those yards, beside the original terminals, with a knob when the group has several grades. Engine sound follows the fuel: automatic from its energy, or set per fuel with Fuel.EngineSound. A fuel can also bring its own fill and drain sounds (Fuel.Sounds, Api.RegisterSound). Fuels now change how engines run: power, fuel use, engine wear, engine heat, starting and emissions on every native diesel, and heat per kg, smoke and emissions on steam. Values are automatic from the fuel's energy, set per group, or given per fuel with Effects (Api.GetEngineEffects, Api.SetAutomaticEngineEffects). Custom Car Loader car mods can ship a BetterFuels.json next to their ccl_bundle; it is loaded automatically when CCL is installed, and tanks, engines and burners without Liveries cover every livery in that mod. Holding a terminal lever in reverse past an empty order now drains the tank live, with nothing to confirm or pay; DrainOptions sets the rate and the pause at zero. Api.SetContents and GetContents set and read a vehicle's own tanks without affecting fees. Api.Terminals chooses the fluid tank selector and the order of the row. The FUEL DRAIN radio mode and Api.EnableRadioDrain from 0.2.4 are removed. A debug panel (turned on in the BetterFuelsApi entry of the UMM window, then shown in game while Alt is held, with a Lock open option that keeps it on screen) fills, drain and set the tanks of the player's car or any car of its train with any grade, show the engine's current fuel and effects, switch automatic effects and sounds, and empty or fill yard stock when the stock provider registers a setter (RegisterStock's optional third argument). FuelGroup.StandardName relabels a native group's standard resource on its terminal, and SteamStandardName relabels it for steam locomotives (Api.IsSteam). FuelType.ForEngine limits a grade to steam or diesel locomotives. Knobs now work with no vehicle in the pit and show why they could not move. Every fuel, coal, water, oil, sand and charging terminal shows NO COMPATIBLE TANK when the vehicle can't take its resource or grade; repair terminals keep the game's INCOMPATIBLE. Service points with an oil terminal get a fluid tank selector between the car selector and the lever terminals once a fluid circuit is registered (RegisterFluidCircuit takes an optional display name). It takes the bay right of the car selector, and every terminal from there on moves one bay right. The oil terminal then offers only the grades for the chosen tank. Fuels in a new group now need a hose, or a spout for solids, unless FuelFeedSetup or Feed says otherwise; their cabinets share the diesel hose already at the service point (Hose names a separate one, with its own pump), or stand at the coal or water tower. Vehicles can override this per livery with Api.RegisterFeed or Feeds in BetterFuels.json, native terminals included. Api.FillingGrade tells grade-tracking mods which grade a debug fill puts into a native container. Every fuel now belongs to a FuelGroup (DieselGroup, CoalGroup, OilGroup, ChargeGroup, WaterGroup, SandGroup or a CustomGroup) and is a FuelGroup.FuelType; Fuel remains as the older name. Ids, groups, kinds and circuits are fixed once registered. Group settings, FuelType.Change and virtual hooks on groups and types let mods change prices, quality, sounds, labels, yards and validation. Builds previously numbered 0.3.0, 0.4.0 and 0.4.1 are now patches 0.2.2, 0.2.3 and 0.2.4, and the planned 0.5.0 is part of this release. Upgrade 0.2.4 in place. These changes compile against B99 but have not yet been tested in game.

## Changes in 0.2.4

Call Api.EnableRadioDrain() to add a FUEL DRAIN comms radio mode. Hold the trigger to drain the selected locomotive's tank. Dedicated cabinets now extend the native row at its own spacing, alternating between both ends. The register, hose gear and readouts beyond an end move out one bay per added cabinet. Track scenery such as the striped grate does not move. Upgrade 0.2.3 in place. These changes compile against B99 but have not yet been tested in game.

## Changes in 0.2.3

Assign TerminalYards to restrict a grade to dedicated green cabinets. Call Api.EnableDraining() to opt into zero-value drain orders. The runtime stays idle with no dependent mod. Build the project to produce Mod/BetterFuelsApi.dll. See SDK/CREATOR.md.

## Changes in 0.2.2

See SDK/CREATOR.md for optional service fluid circuits, per-livery oil modes, reservoir persistence, shared oil terminal controls and the new ServiceLife and Circuit fields. Existing grades need no changes. Game behavior and user controls come from dependent mods.

## Changes in 0.2.1

The optional Fuel.Group and StockPriceFactor fields let a dependent mod share an existing hose or funnel. See the sharing section in SDK/CREATOR.md. The add-on supplies selection controls and any simulation for native tank mixtures. Upgrade 0.2.0 in place. Existing ungrouped content needs no changes.

## Migration from 0.1.0

Keep a copy of old JSON, assets and saves before upgrading. Reference the new DLL, convert the pack owner into a UMM mod, and use Api.RegisterDefinitions in that mod. If the old definitions used the pump, include the SDK pump factory. Keep the same fuel IDs. The car data key is unchanged. Load and save with the owning mod installed to preserve amounts. There is no automatic upgrade of loose packs. Runtime tank registrations should happen before the world loads so that save hooks are ready when the car spawns.

## Windows build

Install the .NET 8 SDK and Unity Mod Manager for the game. In PowerShell from the extracted source directory, run the following command with the appropriate game path.

```powershell
.\Build.ps1 -Game 'C:\Program Files (x86)\Steam\steamapps\common\Derail Valley'
```

The script finds the Managed directory, builds into Mod and creates BetterFuelsApi-Local-UMM.zip. It does not edit the game. If you have a nonstandard UMM installation, set DVManaged to the game's Managed directory and build with dotnet build BetterFuelsApi.csproj -c Release -p:Umm="path to manager DLL folder". The game, Harmony and UMM dependencies are external.

## Verification

The B99 release build and both C# examples compiled. tests/Harness/Checks.csproj builds the offline checks for .NET Framework 4.8 (x64) with Lib.Harmony 2.4.2 against the B99 managed DLLs (set DVManaged). Run `dotnet run --project tests/Harness -c Release -- --shares --sim --parse-only SDK/Examples/*.json SDK/Examples/CCL/BetterFuels.json`. It covers tanks, burners, licenses, saves, fluid circuits, shared grades, fuel groups and types, Change rollback, group hooks, engine sound values, engine effects, tank shares, Custom Car Loader packs and every example pack (158 checks, see tests/results.txt). --sim patches the game's Firebox and runs a real combustion step with and without a grade, and runs the diesel effect hooks against a DieselEngineDirect. Hooks into game methods that call Unity native code cannot be installed outside the game, so terminal, cabinet, knob, audio and a full diesel tick are tested in game. The older --patch mode needs a stubbed environment and does not run offline. Tests do not run as UMM plugins.

The standalone checks load the API with a legacy Packs folder present. They check that only the debug panel's UMM checkbox, and no update callback, content or game hooks, appear. The integration checks then register a tank, burner, engine and two stops in sequence. Full stops and fixed-grade cabinets share one update callback. DeliveryCheck uses an approved test row to exercise the native resource purchase event and save round trip.

Live B99 testing is still needed for placement, hands-on interaction, payment, receipts, vehicle dynamics and compatibility with other mods. Test a spare save with and without the dependent mod. Check licenses, cancellation, several cars, tank restoration and clearing the platform before releasing your mod.
