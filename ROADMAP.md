# BetterFuelsApi roadmap

This is the plan for upcoming changes, not a promise. Items move between releases as testing finds problems. Released versions and their changes are in README.md.

## Release order

| Version | Contents | Status |
|---|---|---|
| 0.2.1 | Current public release (branch `main`) | Released |
| 0.3.0 | Fuel groups and types, shared terminals, group cabinets, stock, fuel and engine sounds | Built, offline checks pass, in-game testing next |
| 0.3.x | Bug fixes found after the 0.3.0 release, nothing new | As needed |
| 0.4.0 | Blending, fuel quality effects, tank car refuelling, Custom Car Loader support, electric expansion | Planning |
| Later | Backlog below | Ideas |

0.3.1 was going to carry blending on its own. Blending is now part of 0.4.0, so 0.3.x releases only fix bugs.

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
- [ ] Upgrade from 0.2.4 with an existing save: tanks, stock and prices load
- [ ] No errors in Player.log with only BetterFuelsApi installed, and with ValleyFuelGrades

Release steps: fix what testing finds under 0.3.0, update the README changelog to drop "not yet tested in game", merge `indev` into `main`, build the zip, upload.

## 0.4.0

### Blending

Tanks today hold one fuel type. Mixed fills are tracked in two separate places: ValleyFuelGrades' `Blend` (an energy ratio per tank) and the engine-sound share tracker in `EngineSounds`. 0.4.0 replaces both with one mixture model in the API.

- A tank holds a mixture: amounts per fuel type within one group. Refilling with a different grade blends, draining removes each part in proportion.
- Mixture properties are worked out from the parts: energy, efficiency, burn rate, ignition and sustain temperatures, power ratio, oil life. The default is weighted by amount. `FuelGroup.Mix(parts)` can be overridden for groups that mix differently, and `FuelType.MixesWith(other)` can forbid a mix.
- The burner, engine power, engine sound and quality effects all read the mixture, so a half-filled premium tank behaves halfway between the two grades.
- API: `Api.GetMixture(car, group)` returns the parts and the blended properties, and `Api.MixtureChanged` fires when a fill or drain changes a mixture.
- Saves: the mixture is stored per tank. ValleyFuelGrades' `Blend` ratio and the 0.3.0 `engineFuel` share are read once and converted, then no longer written.
- ValleyFuelGrades drops its own `Blend` class and uses the API.
- Terminal screen: show the current mixture before buying, e.g. "TANK 60% D-ULTRA".

### Fuel quality affects the engine

This should have been there from the start. Today the effects are scattered: engines registered with `EngineSpec` get power scaled by energy, steam fireboxes get heat from the fuel, ValleyFuelGrades scales consumption by energy, and its hydraulic oil has a service life. Native locomotives with a native-group grade get only consumption and sound. 0.4.0 gives every combustible fuel one set of effects that works on native and registered engines alike.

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
- Station restocking: delivering a loaded tank car to a yard's fuel siding adds its contents to that yard's stock (`Api.RegisterStock`), so stock limits can be raised by hauling fuel in. ValleyFuelGrades uses this for its stock and trust points.
- Loading: a terminal can fill a tank car the same way it fills a loco, at stock price, for carrying to yards without that grade.
- API: `Api.RegisterTankCar(spec)` for modded cars (car id, group, capacity, cargo link), and `Api.Transfer(from, to, units)` for other mods to move fuel.

### Custom Car Loader support

Custom Car Loader locomotives currently need a separate BetterFuelsApi pack that names them by car id. 0.4.0 lets a CCL car carry its fuel setup in its own files.

- A `BetterFuels` section in the CCL car's JSON: tanks (group, capacity, starting fuel), accepted fuels or groups, `EngineSpec` values, and engine sound ports for custom audio.
- Read when CCL loads the car, without a hard dependency: BetterFuelsApi works with or without CCL installed.
- CCL cars that use a native engine type (diesel-electric, hydraulic, mechanical, steam) get grades, quality effects and engine sound with no extra setup.
- SDK: a CCL example car folder and a CREATOR.md section with the JSON fields.
- Checks: parse and validate the CCL section in the offline harness.

### Electric expansion

The charge group sells kWh today with no further model. 0.4.0 adds the properties and events electric mods need.

- Charge rate: a maximum kW per charging point and per car. Charging time follows from the lower of the two.
- Losses: a charging efficiency, so energy bought exceeds energy stored. Losses can depend on charge rate.
- Events: `Api.Plugged`, `Api.Unplugged` and `Api.Charging(car, kW)`, for mods to react to connections.
- Battery state: `Api.GetBattery(car)` returns stored energy, capacity and current flow, read from the car's native battery or a registered battery provider.
- Providers: `Api.RegisterChargeSource(...)` so catenary and battery mods (for example Catenary-DC, CatenaryForCCL, ElectricLocoAddon) can supply energy through the API, priced and logged like a terminal purchase.
- Electricity tariffs: kWh price per yard, and optionally by time of day.
- ChargeGroup settings for all of the above, overridable like other groups.

## Backlog

Ideas for after 0.4.0, in no particular order.

### Economy and stock
- Compatibility with DynamicResourcePrices: grade prices follow its base price changes instead of fighting them.
- Supply events: a yard runs short or gets a price spike for a while, announced on the terminal screen.
- Contracts: CareerManagerAPI jobs to haul fuel to a yard that is short.
- Bulk discounts and loyalty pricing tied to trust points.

### Terminals and stations
- New service points at yards that have none, placed through Locations.
- Portable fuel: a road-truck or jerry-can item for topping up a stranded loco, priced higher than a terminal.
- Terminal screen pages: tank contents, mixture, grade details and price history.
- Knob labels in the player's language through DVLangHelper.

### Fuel types
- Biodiesel and synthetic blends with their own wear and smoke.
- Coke and charcoal as coal-group fuels with different heat and burn rates.
- Wood for steam: low energy, fast burn, sparks.
- Hydrogen or LNG as custom groups, once group cabinets are proven.
- Additives: small items mixed into a tank that change one property (cold flow, cetane, anti-wear).

### Simulation
- Fuel weight already counts toward car mass. Fuel sloshing and centre of mass would be a separate physics mod, but the API can expose the data.
- Temperature: fuel gelling and harder starts in cold weather, if a weather mod exposes temperature.
- Fuel ageing: stored fuel slowly loses quality, so stock rotation matters.
- Leaks: damaged tanks lose fuel over time.

### Modder tooling
- JSON schema for packs, so editors can validate and autocomplete.
- Hot reload: re-read packs in game without restarting, from the UMM settings page.
- In-game debug panel (through BetterModUI if present): tanks, mixtures, effects and registered fuels for the current car.
- More SDK examples: a full custom group with cabinet, a CCL car, a tank car, an electric charge source.
- Offline harness: stub the Unity native calls so terminal and cabinet logic can be checked outside the game.

### API housekeeping
- Remove the `Fuel` compatibility class after a deprecation period, leaving `FuelGroup.FuelType`.
- Versioned save keys with explicit migration steps.
- Document which hooks are stable and which may change.

### ValleyFuelGrades
- Its own git repository, mirroring the BetterFuelsApi workflow.
- Move blending and consumption to the API (0.4.0) and keep only grade data, distribution and stock.
- Regional grades: a few grades only sold in one part of the map.
