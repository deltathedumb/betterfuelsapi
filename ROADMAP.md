# ServiceAPI roadmap

ServiceAPI was BetterFuelsApi until 0.3.0, when Service Terminal API was merged into it.

This is the plan for upcoming changes, not a promise. Items move between releases as testing finds problems. Released versions and their changes are in README.md.

## Release order

| Version | Contents | Status |
|---|---|---|
| 0.2.1 | Current public release, as BetterFuelsApi (branch `main`) | Released |
| 0.3.0 | Fuel groups and types, shared terminals, group cabinets, stock, fuel and engine sounds, engine effects, Custom Car Loader support, service stops built on tracks, terminal icons | Built, offline checks pass, in-game testing next |
| 0.3.x | Bug fixes found after the 0.3.0 release, nothing new | As needed |
| Future | Planned features with no version yet, see Future | Planned |
| Addon | BetterFuels, the official addon: fuel and oil grades, yard stock, random spawn contents | 0.4.0 built, in-game testing next |
| Addon, later | Hoses, hooks, pumps, jerrycans, restock contracts | Planned |

0.3.x releases only fix bugs. Everything after them is in Future until it is given a version.

## 0.3.0: finish and release

Offline checks cover the logic (tests/Fuels/results.txt and tests/Stops/results.txt). Everything that hooks into the game has to be tested in game before release:

- [ ] Selector knob: hover, turning, label on the terminal screen, spring return, choice kept when the pit re-enters the same car
- [ ] Shared terminal pricing: no snap-back to the base price, grade price shown and charged
- [ ] Group cabinets: a new group (e.g. fuel oil) gets one cabinet per yard, at the end of the row clear of the diesel pump, and survives save and load
- [ ] Upgrade from BetterFuelsApi 0.3.0 test builds and Service Terminal API: a save keeps its tanks, grades, stock and built stops. With either old folder still in Mods, ServiceAPI does not load and the log says which to remove
- [ ] Building with the comms radio: build, add, move, transform, reorder, remove and scrap; refused on curves, switches and in other models, with the reason; the cost follows the difficulty; the game's own stops can be edited and put back
- [ ] Icons: a terminal, a knob option, a fuel and a fuel group with an Icon show it the right way up, in the same place and size as the game's; it changes with the knob and goes back to the game's; a missing picture is logged
- [ ] Built stops: grades, knobs and stock work on them, the fluid tank selector uses the free place beside the car selector and moves nothing
- [ ] Fuel feeds: a new liquid's cabinet fills through the diesel hose, and diesel still fills through it too; a group with its own Hose, or at a yard without diesel, gets a working pump (grab, plug in, fill, unplug, return); a new solid's cabinet stands at the coal tower and fills through its spout; NO FILLER on a vehicle with no socket; FuelFeedSetup and Feed LeverOnly fill with the lever alone
- [ ] ServiceAPI without BetterFuels: the game's rows and pumps stay where the game has them, and new radio stops have no space between groups and their pumps beside the terminals
- [ ] Pumps across the track (BetterFuels): the diesel and oil pumps stand side by side across from the terminals, clear of tracks and buildings, and beside the terminals at CW where there is no room; each hose fills only its own fuel, the oil flow sound plays, and steam locos use the lever alone
- [ ] Vehicle feeds: a CCL car with Feeds LeverOnly fills at the original diesel terminal without the hose, and other vehicles still need it; the hose and spout work normally again for the next vehicle
- [ ] Stock page (BetterFuels): read-only, shows only the station's own grades, no clipping or overlap, scrolls, numbers rise as stock refills
- [ ] Random starting stock (BetterFuels): a new save has a different level for each grade and yard, the levels survive save and load and refill with play time, and an existing save keeps its stock
- [ ] DIESEL B7 and STEAM COAL (BetterFuels): label on every diesel and coal terminal's standard position, before and after turning the knob and re-entering the pit
- [ ] Knob changes the terminal label and price, with and without a vehicle in the pit; the status line shows the reason when it can't move
- [ ] Fluid tank selector: one bay right of the car selector, with BetterFuels the row reads repairs, sand, half a terminal of space, oil, diesel, the diesel pump, hose and nozzle moved with their terminal, register, charger and car selector in place, nothing overlapping or in a wall at any station; moved levers, knobs, repairs and the diesel hose still work; knob steps ENGINE OIL / HYDRAULIC OIL on a DH4/DM3, CYLINDER OIL only on steam, oil terminal grades follow the tank, refuses while an oil order is pending, repair and other terminals unaffected
- [ ] NO COMPATIBLE TANK on every fuel, coal, water, oil, sand and charging terminal the vehicle can't use, and when a knob skips to nothing; repair terminals still say INCOMPATIBLE; LOCKED and license messages still show
- [ ] Steam oil: STEAM CYLINDER OIL label on steam locos, engine oil grades refused for steam, ENGINE OIL 15W-40 on diesels
- [ ] Debug controls: the UMM checkbox turns the panel on and is remembered; holding Alt shows the window and frees the mouse; Lock open keeps it after Alt is released (not clickable until Alt is held again); clicks on the window don't operate cab controls behind it; the window drags and scrolls. The panel fills and drains native, custom and reservoir tanks with a chosen grade; engine fuel and effects update; yard stock Empty/Full
- [ ] Fill and drain sounds: custom clips load, native flow sound is silenced while they play
- [ ] Draining: holding the lever in reverse takes back a fill, pauses half a second, then the gauge falls live; letting go stops it; it also starts from neutral and on a full tank; the UMM log says how much drained or why nothing did; water, sand and repairs still stop at zero
- [ ] Random spawn contents (BetterFuels): station locomotives arrive with varied fuel, oil and sand, the UMM log lists them, the career manager shows no fee for the missing part, and reloading keeps the levels
- [ ] Settings page (BetterFuels, Ctrl+F10): every section opens, changes apply live or at the next load as labelled, and survive a restart
- [ ] Engine sound: pitch and volume follow the grade on DE2, DE6, DH4, DM3 and S060/S282, the automatic change can be turned off, and an explicit `EngineSound` overrides it
- [ ] Engine effects: D-ULTRA gives more power and less fuel use, wear and heat on a DE2/DE6/DH4/DM3 than B50; the engine starts and the effect fades after a standard top-up; EngineEffects false in BetterFuels restores stock behaviour
- [ ] Steam effects: smokeless coal gives more boiler heat per shovel and thinner smoke on S060/S282, lignite the reverse
- [ ] Premium grades (D-ULTRA, SMOKELESS, SYNTHETIC ULTRA, HVLP 46 ULTRA) appear at the planned urban and suburban yards
- [ ] Custom Car Loader: a CCL car mod with SDK/Examples/CCL/BetterFuels.json gets its tank and burner, a broken file logs an error under the car mod's id, and nothing is scanned without CCL installed
- [ ] CCL cars on native engines (e.g. DE6-981, BR86) take yard grades and engine sound with no BetterFuels.json
- [ ] Upgrade from 0.2.4 with an existing save: tanks, stock and prices load
- [ ] No errors in Player.log with only ServiceAPI installed, and with BetterFuels

Release steps: fix what testing finds under 0.3.0, update the README changelog to drop "not yet tested in game", merge `indev` into `main`, build the zip, upload.

## Future

Planned features with no version yet. Versions are given after 0.3.0 is released.

The API stays content-neutral: new fuels (biodiesel, wood, hydrogen and so on) belong in content mods such as BetterFuels, not on this list.

### Blending

Tanks today hold one fuel type. Mixed fills of native tanks are tracked as one dominant grade and its share (the share tracker behind engine sound and engine effects), and BetterFuels keeps a volume-weighted oil life in its `Blend`. This replaces both with one mixture model in the API.

- A tank holds a mixture: amounts per fuel type within one group. Refilling with a different grade blends, draining removes each part in proportion.
- Mixture properties are worked out from the parts: energy, efficiency, burn rate, ignition and sustain temperatures, power ratio, oil life. The default is weighted by amount. `FuelGroup.Mix(parts)` can be overridden for groups that mix differently, and `FuelType.MixesWith(other)` can forbid a mix.
- The burner, engine power, engine sound and engine effects all read the mixture, so a half-filled premium tank behaves halfway between the two grades.
- API: `Api.GetMixture(car, group)` returns the parts and the blended properties, and `Api.MixtureChanged` fires when a fill or drain changes a mixture.
- Saves: the mixture is stored per tank. BetterFuels' `Blend` ratio and the 0.3.0 `engineFuel` share are read once and converted, then no longer written.
- BetterFuels drops its own `Blend` class and uses the API.
- Terminal screen: show the current mixture before buying, e.g. "TANK 60% D-ULTRA".

### Tank car refuelling

Fuel moves by rail as well as from terminals.

- A tank car can carry a fuel type as a tank: native tank cars carrying Diesel, and modded ones such as DV8KGalTankcar. The car's cargo amount and the tank stay in step.
- Refuelling from a coupled tank car: a comms radio mode transfers fuel from a tank car into a loco or tender in the same consist at a fixed rate, with the fill sound. The grade and mixture carry across.
- Fuel tenders for diesels: a tank car marked as a tender feeds the coupled loco's tank automatically, so long diesel runs can carry extra fuel.
- Transfers are the groundwork for restocking stations by rail (see Future: Restock contracts).
- Loading: a terminal can fill a tank car the same way it fills a loco, at stock price, for carrying to yards without that grade.
- API: `Api.RegisterTankCar(spec)` for modded cars (car id, group, capacity, cargo link), and `Api.Transfer(from, to, units)` for other mods to move fuel.

### Electric expansion

The charge group sells kWh today with no further model. This adds the properties and events electric mods need.

- Charge rate: a maximum kW per charging point and per car. Charging time follows from the lower of the two.
- Losses: a charging efficiency, so energy bought exceeds energy stored. Losses can depend on charge rate.
- Events: `Api.Plugged`, `Api.Unplugged` and `Api.Charging(car, kW)`, for mods to react to connections.
- Battery state: `Api.GetBattery(car)` returns stored energy, capacity and current flow, read from the car's native battery or a registered battery provider.
- Providers: `Api.RegisterChargeSource(...)` so catenary and battery mods (for example Catenary-DC, CatenaryForCCL, ElectricLocoAddon) can supply energy through the API, priced and logged like a terminal purchase.
- Electricity tariffs: kWh price per yard, and optionally by time of day.
- ChargeGroup settings for all of the above, overridable like other groups.

### Sanding

Sand is sold today as the `dv.sand` group (inert, kg, not drainable) and has no model beyond the native sander. Sanding gets the same treatment as fuel.

- Sand types: grades within the sand group that change how much adhesion the sander adds and how fast it is used. Automatic from the sand's properties relative to the group, with per-type overrides, like engine sound.
- Sander flow: sand used per second follows the sander setting and the sand type, so coarse or poor sand runs out sooner.
- Wet or poor sand clogs the sander now and then until it clears, set per type.
- Rail conditions: sand matters more on wet or leaf-covered rail, if the game or a weather mod exposes rail adhesion.
- Yard grades and stock: sand types use the existing selector knob, stock and terminals, so BetterFuels or other content mods can sell them.
- API: `SandGroup.SandEffect(type)` (automatic, overridable), `FuelType.SandEffect` for explicit values, `Api.GetSandEffect(car)`, and an event when a sander runs dry.
- Engine sound ports and fill sounds work for sand as for other groups (`sander.*` ports).

### Restock areas and transfers

The API side of the official addon's restock contracts and tools (see Official addon).

- Each station gets a restock area: a siding or spot beside the service point where a loaded tank car can stop and unload into the station's stock (`Api.RegisterStock`). Placed per station through Locations, like terminals.
- Unloading runs at a fixed rate while the car is stopped there, with the fill sound, and shows progress on a screen or sign at the area.
- Built on tank car refuelling.
- API: `Api.RegisterRestockArea(...)` for custom stations and maps, `Api.Restocked(station, fuel, units)` for mods to react, and a way to find the tank under a point in the world so items and gadgets can connect to any tank (loco, tender, tank car, station stock).

### DynamicResourcePrices compatibility

- Grade prices follow DynamicResourcePrices' base price changes instead of being overwritten by them, or overwriting them.
- Soft dependency: detected when installed, nothing changes when it is not.

### New service points

- Fuel terminals at yards that have none today, placed through Locations with the same cabinets, knob and stock as native ones.
- Custom maps (Mapify) can declare service points in their own data.

### Fuel ageing

- Fuel in a tank or station stock slowly loses quality over in-game time, so stock rotation and fresh fuel matter.
- The rate is a group setting with per-fuel overrides. Some groups (sand, water) do not age.
- Feeds into the engine effects: old fuel gives less power and more wear.

### Tank leaks

- A damaged tank loses fuel over time until the car is repaired.
- The leak rate follows the car's damage. Leaked fuel is gone, not refunded.
- Optional visible drip or puddle effect.

### Cold weather starts

- Harder diesel starts and fuel gelling in cold weather, and slower lighting of steam fires.
- Needs a temperature source: read from a weather mod if one exposes it, otherwise off.
- Group setting for how sensitive a fuel is to cold, with per-fuel overrides (cold-flow grades).

### Devkit

A built-in developer mode, off by default and turned on from the UMM settings page. Nothing changes for players who leave it off.

- Debug panel: the first part is in 0.3.0 (fill, drain and set tanks with any grade, engine fuel and effects, yard stock). Still to come: mixtures in detail, registered fuels, BetterModUI support.
- Hot reload: re-read packs in game without restarting.
- Cheats for testing: set tank contents, spawn a fuel or tank car, fill or empty a station's stock, skip ageing time.
- Validation report: every loaded pack and its warnings in one list.
- Log overlay for ServiceAPI messages, so Player.log is not needed while developing.

### JSON schema

- A schema for packs, so editors validate and autocomplete them.
- Shipped in the SDK and kept in step with the parser by the offline checks.

### API housekeeping

- Remove the `Fuel` compatibility class after a deprecation period, leaving `FuelGroup.FuelType`.
- Versioned save keys with explicit migration steps.
- Document which hooks are stable and which may change.

## Official addon

BetterFuels is the official addon: a separate mod that requires ServiceAPI. It adds fuel and oil grades, yard stock and random spawn contents today. The hands-on fuel handling below is planned and not built.

### Hose (item)

- Siphons one tank to another: connect one end to the source tank and the other to the destination, and fuel flows from higher to lower.
- Works with any tank the API knows: locos, tenders, tank cars, station stock and jerrycans.
- Only moves fuel between tanks of the same group. The mixture carries across (blending).
- Flow rate depends on the height difference and hose length. Without a pump, fuel cannot flow uphill.
- Hoses can be joined end to end for longer runs.

### Hose Hook (gadget)

- Placed on walls, posts and cars to hang hoses off the ground.
- Keeps long runs tidy and stops a hose from sagging and blocking the flow, which is what makes long-distance pumping practical.

### Pump (powered gadget)

- Placed inline on a hose. Adds lift and suction, so fuel moves uphill, over longer distances and faster.
- Needs power through the game's gadget power system. Without power it acts as a closed valve.
- Settable flow direction and rate.

### Jerrycan (item)

- Bought empty at a shop.
- Filled at a fuel stop by bringing it within range of a terminal, paid at the terminal's grade price like any other fill.
- Holds one fuel at a time, with its grade and mixture. Pours into a tank directly or through a hose.
- Useful for stranded locos and for small top-ups away from a service point.

### Restock contracts

- The only way stations get their stock back: when a station's fuel stock runs low or empty, a contract is generated automatically to refill it. No contracts are generated for stations that are well stocked.
- The contract asks for tank cars of that fuel to be delivered to the station's restock area and unloaded there. The job completes once the stock is refilled.
- Generated through CareerManagerAPI like other jobs, and paid on completion.
- Replaces the hourly refill (trust points were removed in BetterFuels 0.4.0): stock only comes back through deliveries.

## Unsorted ideas

Not reviewed yet. They may be dropped.

- Terminal screen pages: tank contents, mixture, grade details and price history.
- Knob labels in the player's language through DVLangHelper.
- Expose fuel amounts and positions for physics mods (sloshing, centre of mass).
- BetterFuels in its own git repository.
