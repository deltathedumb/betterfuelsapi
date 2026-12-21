# BetterFuelsApi 0.2.1 • developer SDK

Targeted at Derail Valley Build 99, .NET Framework 4.8 and Unity Mod Manager. The runtime consists of Info.json and BetterFuelsApi.dll. Only install the UMM archive in the game. Keep the SDK in your development workspace.

Reference Mod/BetterFuelsApi.dll with Copy Local disabled. Read SDK/CREATOR.md for registration and asset conventions. The SDK includes SampleMod.cs, PumpExample.cs, BuildBetterFuelsApiBundle.cs and five JSON examples. The Unity Editor script belongs in Assets/Editor. Only a dependent mod can register definitions. No content is loaded from the API's own directory.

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

The B99 release build and both C# examples compiled. The offline checks used .NET 8, Harmony 2.4.2, B99 managed references and stubs for Unity native calls. No game DLLs are bundled. See tests/results.txt for individual results. Checks.cs and DeliveryCheck.cs are compiled together with the runtime sources. ReleaseSmoke.cs is a separate executable referencing the release DLL. Tests require a managed test environment with Unity native calls stubbed out. They do not run as UMM plugins.

The standalone checks load the API with a legacy Packs folder present. They check that no GUI, update callback, content or game hooks appear. The integration checks then register a tank, burner, engine and two stops in sequence. Only station registration starts the service-point update callback. DeliveryCheck uses an approved test row to exercise the native resource purchase event and save round trip.

Live B99 testing is still needed for placement, hands-on interaction, payment, receipts, vehicle dynamics and compatibility with other mods. Test a spare save with and without the dependent mod. Check licenses, cancellation, several cars, tank restoration and clearing the platform before releasing your mod.
