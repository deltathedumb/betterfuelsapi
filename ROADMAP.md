# BetterFuelsApi roadmap

This is the plan for upcoming changes, not a promise. Items move between releases as testing finds problems. Released versions and their changes are in README.md.

## Release order

| Version | Contents | Status |
|---|---|---|
| 0.2.1 | Current public release (branch `main`) | Released |
| 0.3.0 | Fuel groups and types, shared terminals, group cabinets, stock, fuel and engine sounds, Custom Car Loader support | Built, offline checks pass, in-game testing next |
| 0.3.x | Bug fixes found after the 0.3.0 release, nothing new | As needed |
| Future | Planned features with no version yet, see Future | Planned |
| Addon | Official addon: hoses, hooks, pumps, jerrycans, restock contracts | Planned |

0.3.x releases only fix bugs. Everything after them is in Future until it is given a version.

## 0.3.0: finish and release

Offline checks cover the API logic (83 checks, tests/results.txt). Everything that hooks into the game has to be tested in game before release:

- [ ] Selector knob: hover, turning, label on the terminal screen, spring return, choice kept when the pit re-enters the same car
- [ ] Shared terminal pricing: no snap-back to the base price, grade price shown and charged
- [ ] Group cabinets: a new group (e.g. fuel oil) gets one cabinet per yard, placed beside the row without overlapping, and survives save and load
- [ ] Stock page (ValleyFuelGrades): no clipping or overlap, buying stock, trust points
- [ ] Fill and drain sounds: custom clips load, native flow sound is silenced while they play
- [ ] Radio FUEL DRAIN: blowdown sound plays and stops with the drain
- [ ] Engine sound: pitch and volume follow the grade on DE2, DE6, DH4, DM3 and S060/S282, the automatic change can be turned off, and an explicit `EngineSound` overrides it
- [ ] Premium grades (D-ULTRA, SMOKELESS, SYNTHETIC ULTRA, HVLP 46 ULTRA) appear at the planned urban and suburban yards
- [ ] Custom Car Loader: a CCL car mod with SDK/Examples/CCL/BetterFuels.json gets its tank and burner, a broken file logs an error under the car mod's id, and nothing is scanned without CCL installed
- [ ] CCL cars on native engines (e.g. DE6-981, BR86) take yard grades and engine sound with no BetterFuels.json
- [ ] Upgrade from 0.2.4 with an existing save: tanks, stock and prices load
- [ ] No errors in Player.log with only BetterFuelsApi installed, and with ValleyFuelGrades

Release steps: fix what testing finds under 0.3.0, update the README changelog to drop "not yet tested in game", merge `indev` into `main`, build the zip, upload.

## Future

Planned features with no version yet. Versions are given after 0.3.0 is released.

The API stays content-neutral: new fuels (biodiesel, wood, hydrogen and so on) belong in content mods such as ValleyFuelGrades, not on this list.

### Blending

Tanks today hold one fuel type. Mixed fills are tracked in two separate places: ValleyFuelGrades' `Blend` (an energy ratio per tank) and the engine-sound share tracker in `EngineSounds`. This replaces both with one mixture model in the API.

- A tank holds a mixture: amounts per fuel type within one group. Refilling with a different grade blends, draining removes each part in proportion.
- Mixture properties are worked out from the parts: energy, efficiency, burn rate, ignition and sustain temperatures, power ratio, oil life. The default is weighted by amount. `FuelGroup.Mix(parts)` can be overridden for groups that mix differently, and `FuelType.MixesWith(other)` can forbid a mix.
- The burner, engine power, engine sound and quality effects all read the mixture, so a half-filled premium tank behaves halfway between the two grades.
- API: `Api.GetMixture(car, group)` returns the parts and the blended properties, and `Api.MixtureChanged` fires when a fill or drain changes a mixture.
- Saves: the mixture is stored per tank. ValleyFuelGrades' `Blend` ratio and the 0.3.0 `engineFuel` share are read once and converted, then no longer written.
- ValleyFuelGrades drops its own `Blend` class and uses the API.
- Terminal screen: show the current mixture before buying, e.g. "TANK 60% D-ULTRA".

### Fuel quality affects the engine

This should have been there from the start. Today the effects are scattered: engines registered with `EngineSpec` get power scaled by energy, steam fireboxes get heat from the fuel, ValleyFuelGrades scales consumption by energy, and its hydraulic oil has a service life. Native locomotives with a native-group grade get only consumption and sound. This gives every combustible fuel one set of effects that works on native and registered engines alike.

The model follows engine sound: automatic by default, worked out from the fuel's properties relative to its group, with explicit per-fuel overrides.

- Power: maximum output scales with energy and power ratio, capped by the engine's `MaxPowerRatio`.
- Consumption: units burned per unit of work scale inversely with useful energy. This moves from ValleyFuelGrades into the API.
- Wear: a `WearRate` multiplier on engine damage while running. Poor fuel wears faster, premium fuel slower.
- Heat: engine temperature rise scales with the fuel, so poor fuel can overheat a hard-working engine.
- Starting: ignition and sustain temperatures affect cold starts on diesels and lighting a steam fire.
- Smoke: exhaust particle density and colour can follow the fuel (smokeless coal, dirty diesel), as an optional cosmetic hook like engine sound.
- Wrong fuel: putting a fuel from the wrong group in a tank, or water contamination, damages the engine until the tank is drained. Each group decides what counts as wrong through `FuelGroup.Contaminates(fuel)`.
- API: `FuelGroup.EngineEffect(fuel)` (automatic formula, overridable per group), `FuelType.EngineEffect` (explicit overrides, any field left null stays automatic), `Api.SetAutomaticEngineEffects(bool)`, `Api.GetEngineEffect(car)`.
- ValleyFuelGrades: grades describe their effects in Grades.json, and the README table lists power, consumption and wear per grade.

### Tank car refuelling

Fuel moves by rail as well as from terminals.

- A tank car can carry a fuel type as a tank: native tank cars carrying Diesel, and modded ones such as DV8KGalTankcar. The car's cargo amount and the tank stay in step.
- Refuelling from a coupled tank car: a comms radio mode, next to FUEL DRAIN, transfers fuel from a tank car into a loco or tender in the same consist at a fixed rate, with the fill sound. The grade and mixture carry across.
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
- Yard grades and stock: sand types use the existing selector knob, stock and terminals, so ValleyFuelGrades or other content mods can sell them.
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
- Feeds into the fuel quality effects: old fuel gives less power and more wear.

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

- Debug panel (through BetterModUI if present): tanks, mixtures, effects, stock and registered fuels for the current car and station.
- Hot reload: re-read packs in game without restarting.
- Cheats for testing: set tank contents, spawn a fuel or tank car, fill or empty a station's stock, skip ageing time.
- Validation report: every loaded pack and its warnings in one list.
- Log overlay for BetterFuelsApi messages, so Player.log is not needed while developing.

### JSON schema

- A schema for packs, so editors validate and autocomplete them.
- Shipped in the SDK and kept in step with the parser by the offline checks.

### API housekeeping

- Remove the `Fuel` compatibility class after a deprecation period, leaving `FuelGroup.FuelType`.
- Versioned save keys with explicit migration steps.
- Document which hooks are stable and which may change.

## Official addon

A separate mod, published alongside BetterFuelsApi and built only on its public API. It adds hands-on fuel handling. Name to be decided.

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
- Replaces the trust system: stock no longer depends on trust points, only on deliveries.

## Unsorted ideas

Not reviewed yet. They may be dropped.

- Terminal screen pages: tank contents, mixture, grade details and price history.
- Knob labels in the player's language through DVLangHelper.
- Expose fuel amounts and positions for physics mods (sloshing, centre of mass).
- ValleyFuelGrades in its own git repository.
