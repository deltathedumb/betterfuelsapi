# ServiceAPI 0.3.0

One mod for everything at Derail Valley's service points. It lets other mods add fuels, tanks, grades and terminals, and it lets players build their own service stops with the comms radio.

ServiceAPI replaces **BetterFuelsApi** and **Service Terminal API**. Built for B99.

> **Slightly untested.** 0.3.0 passes its automated checks, but not everything has been tried in the game yet. Back up your save before updating, and please report anything odd.

## Install

1. Close the game and back up your save.
2. Remove the `BetterFuelsApi` and `ServiceTerminalApi` folders from `Mods` if you have them. ServiceAPI refuses to load beside either one, and the log says so.
3. Install ServiceAPI with Unity Mod Manager, then the mods that need it.

By itself ServiceAPI adds only its settings page (Ctrl+F10). Building stops with the radio is off until you turn it on there.

Saves carry over. Tanks, grades and stops you built under the old mods are read from the same place in the save.

## Building with the comms radio

Turn on "Build service stops with the comms radio" on the settings page (Ctrl+F10). It is off by default. Then pick SERVICE STOPS on the radio. The arrows or scroll wheel step through a list, and pressing picks.

1. Aim at a track and press. This builds the pit trigger, marked by the striped plate with the steel grate, with a loco selector and a cash register on the side of the track you aimed at. The arrows on the plate show where to stop.
2. Pick terminals to add. Each has its own price. Sets such as ALL REPAIRS add several at once as their own group.
3. Aim at your stop and press to change it later:

| Menu | What it does |
| --- | --- |
| Add a terminal | Adds to the group you aimed at. "Start a new group" makes the next one stand apart |
| Move parts | Aim at parts and press to pick as many as you like, or pick all. Then **carry** them (aim where they go, turn them with the arrows and press) or **transform** them (set the exact distance along and from the track, height and turn, in steps of 1 cm to 1 m) |
| Change the order | Moves a terminal left or right |
| Move the pit trigger | Moves it to another spot on a track. Nothing else moves |
| Remove a terminal | Gives back part of what you paid |
| Scrap the stop | Removes all of it, with the same refund |

Only the pit trigger is fixed to a track. New terminals line up in a row by themselves until you move them, each fuel pump beside the terminals. Coal and water towers start across the track, on the nearest free place. A mod can choose another layout: BetterFuels leaves a space between repairs and fuels and puts the pumps across the track. Everything works wherever it stands, as long as the vehicle is on the trigger and the hose reaches.

Parts have no collision while you carry or transform them. Press while aiming at the sky to put them back.

### Where you can build

- Stops go on straight track only, away from switches, turntables and track ends.
- Parts and the plate have to keep clear of tracks, buildings, other models and each other. The radio says what is wrong, and the mod's log names the object. Only models with collision can be found.

Both rules can be turned off under "Developer controls" on the settings page. Stops that already stand are left alone, and stops added by mods are never refused.

### Stops that are already in the world

Aim at one of the game's own service stops, or a stop from another mod, and press to edit it the same way. You can move its parts, add terminals it doesn't have, take some away or move its pit trigger. Nothing is replaced until you change something, and "Put it back" in its menu undoes everything and returns your money by the same refund as scrapping. What came with the stop costs nothing to move and gives nothing back when removed.

This can be turned off on the settings page.

Your stops and changes are stored in the save.

### Cost and difficulty

Every difficulty has its own cost: not allowed, free, cheap (50%), normal or expensive (200%). Comfort starts at cheap, Standard at normal and Realistic at expensive. The game's own difficulties keep these. For a difficulty of your own, set it on the game's difficulty screen under "Building service stops". Prices and the refund are on the settings page.

## For modders

| Guide | What it covers |
| --- | --- |
| [SDK/CREATOR.md](SDK/CREATOR.md) | Fuels, grades, tanks, engines, burners, engine sound and effects, Custom Car Loader cars |
| [SDK/STOPS.md](SDK/STOPS.md) | Service stops, terminals, knobs, hoses and towers, licenses, icons |

Add `"Requirements": ["ServiceAPI-0.3.0"]` to your mod's Info.json, reference `ServiceAPI.dll` with Copy Local off, and use the namespace `ServiceAPI`. Everything is on one class, `ServiceAPI.Api`. The SDK has two C# samples, JSON examples, an example icon and a Unity Editor script for bundles.

### Moving from the old mods

- Change the requirement to `ServiceAPI-0.3.0`, the reference to `ServiceAPI.dll` and `using BetterFuelsApi;` to `using ServiceAPI;`. Mods built against BetterFuelsApi 0.2.x have to be rebuilt.
- Names from BetterFuelsApi are unchanged, and so are `BetterFuels.json` in car mods, `ServiceTerminals.json`, and all fuel and stop IDs.
- These names from Service Terminal API are different, because fuel groups already had them:

| Service Terminal API | ServiceAPI |
| --- | --- |
| `Api.Terminals`, `Api.Stops` | `Api.TerminalDefs`, `Api.StopDefs` |
| `Api.Groups`, `Api.GetGroup`, `Api.RegisterGroup` | `Api.TerminalSets`, `Api.GetTerminalSet`, `Api.RegisterTerminalSet` |
| `TerminalGroupDef`, `Pack` | `TerminalSetDef`, `StopPack` |
| `Api.RegisterPack` | `Api.RegisterStops` |
| `Api.GetStatus` | `Api.GetStopStatus`, for stops of either kind |
| `"Groups"` in ServiceTerminals.json | `"Sets"` |

## Changes in 0.3.0

**One mod**
- BetterFuelsApi and Service Terminal API are now ServiceAPI, with one settings page.
- The icon on top of a terminal can be changed: for a terminal, a knob option, a fuel, a fuel group or a fixed stop, or from code.

**Terminals**
- Grades with TerminalYards share the original terminal and hose, with a selector knob to the right of the lever. The cabinets and row layout of 0.2.4 are gone.
- A fuel in a new group gets one cabinet per group at its yards, with its own hose, or at the coal or water tower. FuelFeedSetup, Feed and Hose change that, and vehicles have the last word through Api.RegisterFeed or Feeds.
- Service points with an oil terminal get a tank selector once a fluid circuit is registered. Terminals otherwise stay where the game has them. Api.StopLayout lets a mod put them in another order, space them and place the pumps, at the game's service points and at built stops.
- Api.RegisterStock limits yard grades to a stock.
- StandardName and SteamStandardName name the standard resource. ForEngine limits a grade to steam or diesel locomotives.
- Every fuel terminal shows NO COMPATIBLE TANK for a vehicle that can't take its resource or grade.

**Fuels and engines**
- Every fuel belongs to a FuelGroup. Group settings, FuelType.Change and virtual hooks change prices, quality, sounds, labels, yards and validation.
- Fuels change engine power, fuel use, wear, heat, starting and emissions on diesels, and heat, smoke and emissions on steam. They also change the engine sound, and can bring their own fill and drain sounds.
- Sand grades are sold from the original sand terminal and change how much grip the sander adds and how fast it uses sand.
- Holding a terminal lever in reverse past an empty order drains the tank. The FUEL DRAIN radio mode and Api.EnableRadioDrain from 0.2.4 are removed.
- Api.SetContents and GetContents set and read a vehicle's own tanks without affecting fees.
- Custom Car Loader car mods can ship a BetterFuels.json.

**Service stops**
- Players can build stops on tracks with the comms radio, and edit the game's own. Mods can add them from a file or code.

**Testing**
- A debug panel, turned on from the settings page and shown while Alt is held, fills, drains and sets tanks and yard stock.

Builds previously numbered 0.3.0, 0.4.0 and 0.4.1 are patches 0.2.2, 0.2.3 and 0.2.4 of BetterFuelsApi.

## Earlier changes (BetterFuelsApi)

- **0.2.4:** FUEL DRAIN radio mode. Dedicated cabinets extend the native row.
- **0.2.3:** TerminalYards restricts a grade to chosen yards. Api.EnableDraining.
- **0.2.2:** Fluid circuits, per-livery oil modes, reservoir persistence, ServiceLife and Circuit.
- **0.2.1:** Fuel.Group and StockPriceFactor share an existing hose or funnel.
- **0.2.0:** Definitions are registered by a mod. Loose packs are no longer loaded: turn an old pack's owner into a mod that calls Api.RegisterDefinitions, and keep the same fuel IDs.

## Windows build

Install the .NET 8 SDK and Unity Mod Manager for the game. In PowerShell, from the source folder:

```powershell
.\Build.ps1 -Game 'C:\Program Files (x86)\Steam\steamapps\common\Derail Valley'
```

This builds into `Mod` and makes `ServiceAPI-Local-UMM.zip`. It does not touch the game. With an unusual UMM installation, set DVManaged to the game's Managed folder and run `dotnet build ServiceAPI.csproj -c Release -p:Umm="path to the folder with UnityModManager.dll"`.

## Tests

Both suites run without the game, against its B99 DLLs. Set DVManaged first.

| Suite | Run | Covers |
| --- | --- | --- |
| tests/Fuels | `dotnet run --project tests/Fuels -c Release -- --shares --sim --parse-only SDK/Examples/*.json SDK/Examples/CCL/BetterFuels.json` | Fuels, groups, tanks, burners, saves, circuits, engine sound and effects, draining, Custom Car Loader packs |
| tests/Stops | `dotnet build tests/Stops -c Release`, then `tests/Stops/bin/Release/net48/Tests.exe` | Layout, parts, clearance, prices, files and export, licenses, knobs, icons, settings |

The latest output of each is in its `results.txt`. Placement, hands-on use, payment and sound need the game. Test on a spare save.
