# Service stops: guide for modders

Create service stops anywhere on the tracks, with your own terminals. Fuels, tanks and grades are in [CREATOR.md](CREATOR.md).

## Components

Every stop is made of the same pieces, each a copy of the game's own:

| Component | What it is |
| --- | --- |
| Cash register | One per stop |
| Loco selector | One per stop. Chooses the vehicle on the pit trigger |
| Tank selector | Chooses between a vehicle's oil tanks. Stops with an oil terminal have one while a mod sells something for a second tank, such as hydraulic oil |
| Terminal | A lever cabinet for one fuel or repair: with the lever alone, with a hose outlet or with a tower. Any of them can have a selector knob |
| Diesel outlet, power outlet | A pump or charging box with its hose |
| Coal tower, water tower | A tower with its spout |

Every fuel type has a terminal of its own, and its outlet or tower belongs to that terminal only. Terminals can stand together in a group and move as one.

## Data for modders

The settings page copies the exact data for a stop as JSON or C#:

- **Where you are standing** gives the nearest track point with a simple row on your side of it.
- **Any stop in the world** gives every part where it stands now. Build it with the radio, copy it, and paste it into your mod.
- **Write all my stops to a file** makes a ready `ServiceTerminals.json` in this mod's `Exports` folder.

## Adding stops from a mod

Put `ServiceTerminals.json` next to your mod's Info.json and add `ServiceAPI` to its Requirements. No code is needed. See `SDK/ServiceTerminals.json` in the source for a full example.

```json
{
  "Stops": [
    {
      "Id": "mymod.farm", "Name": "FARM STOP",
      "Track": "[Y]_[FM]_[A-01-P]", "Distance": 120.5, "Side": "Right",
      "Terminals": ["repairs", "diesel-service"]
    }
  ]
}
```

- `Track` and `Distance` place the pit trigger. `Position` is the same point in world coordinates. Give it too: it picks the right track when names repeat and finds the spot if a track changes.
- `Terminals` is the short form: one row on that `Side`. `Parts` is the full form, with a place for every piece.
- A part has a `Kind` (LocoSelector, CashRegister, TankSelector, Group or Outlet), and `At` and `Turn` for its place. `At` is metres from the pit trigger: right of the track, up, and along it. `Turn` is degrees clockwise from facing along the track. Leave `At` out to line the part up automatically.
- A Group lists its `Terminals` from the player's left to right. An Outlet names the terminal it is `For`. Missing selectors, registers and outlets are added.
- `Plate` is the striped plate on the track: `"Grate"` (the default), `"Solid"` or `"None"`.
- `Replaces` puts the stop in place of one of the game's own. It is the world position of that stop's pit trigger. To get it, edit the stop with the radio and copy its data.
- An Outlet for a coal or water tower can choose its look with `Model`: `CoalServiceStation01`, `CoalServiceStation02`, `WaterServiceStation01` or `WaterServiceStation02`.
- A stop can have one terminal per resource.

Built-in terminals: `body`, `wheels`, `mechanical`, `electrical`, `sand`, `oil`, `diesel`, `charger`, `water`, `coal`. Built-in sets: `repairs`, `diesel-service`, `steam-service`.

### Your own terminals and sets

```json
{
  "Terminals": [
    {"Id": "mymod.farm-diesel", "Name": "FARM DIESEL", "Resource": "Fuel", "Section": "fuels", "Price": 9000, "PriceMultiplier": 0.85, "Label": "FARM DIESEL"}
  ],
  "Sets": [
    {"Id": "mymod.farm-set", "Name": "FARM SET", "Terminals": ["sand", "oil", "mymod.farm-diesel"]}
  ]
}
```

`Resource` is one of Fuel, Oil, Sand, Water, Coal, ElectricCharge, Car_DMG, Wheels_DMG, MechanicalPowertrain_DMG or ElectricalPowertrain_DMG. `Spout` is DieselOutlet, PowerOutlet, CoalTower, WaterTower or None for the lever alone; leave it out for what the game gives that resource. `Price` is what it costs to add with the radio, and `PriceMultiplier` changes what it charges for the resource. `Section` says what the terminal belongs with, for a mod's layout to space them by. Your terminals and sets also appear in the radio's list.

### The icon on top

Every terminal has a small plate with an icon on top. `Icon` changes it:

| Value | Shows |
| --- | --- |
| `body`, `wheels`, `mechanical`, `electrical`, `sand`, `oil`, `diesel`, `charger`, `water`, `coal` | The game's own icon of that name |
| `"icons/farm.png"` | A .png or .jpg in your mod's folder |
| `"mymod.farm"` | A picture registered from code |

It can be set in several places. The first one that applies is shown:

1. `Api.SetIcon(terminal, icon)`, for one terminal
2. A fixed stop's `Icon` (Stops in a fuel definition)
3. The `Icon` of the fuel selected on the terminal
4. The `Icon` of the chosen knob option
5. The terminal's `Icon`
6. The `Icon` of the fuel group
7. The game's

So the icon follows the knob. A fuel or option without one leaves the terminal's.

Pictures are square, and 512 x 512 is plenty. Clear parts show the light grey of the game's plate. The game's icons are a circle 69% of the width in the middle, half teal and half the resource's colour, with a light symbol. `SDK/icon.png` is an example to start from.

```csharp
Api.RegisterIcon("mymod.farm", Path.Combine(mod.Path, "farm.png"));   // or a Texture2D
Api.GetGroup("dv.oil").Icon = "mymod.farm";                           // every oil terminal
Api.SetIcon(module, "mymod.farm");                                    // one terminal; null undoes it
```

Outside a definition file, a file name needs your mod's folder: `Api.RegisterTerminal(def, mod.Path)`. If a picture is missing or can't be read, the terminal keeps the game's icon and the log says why.

### Licenses

A terminal, one of its `Options` or a whole stop can need licenses:

```json
"Licenses": {"All": ["job:Hazmat1"], "Any": ["general:JNR D51", "general:S060"]}
```

Every license in `All` is needed, and one of those in `Any`. A locked terminal shows which license it needs and takes no orders, and it can't be bought with the radio either. It opens as soon as the player has the license.

- `general:` and `job:` are the licenses the career manager sells. That includes licenses other mods add to the game, such as locomotive licenses made with DV Custom Licenses. Use the `Identifier` from their `license.json`, spaces and all.
- `custom:` is a test of your own: `Api.RegisterLicense("mymod.permit", () => owned, "Fuel Permit")`.

"Copy the list" on the settings page copies the ID and name of every license in your game. A license that doesn't exist, because its mod is missing, keeps things locked, and the log says so.

### A knob beside the lever

Give a terminal `Options` and it gets a selector knob to the right of its lever, like the knobs for fuel grades. One cabinet then sells several things:

```json
{
  "Id": "mymod.blends", "Name": "DIESEL BLENDS", "Resource": "Fuel", "Price": 18000,
  "Options": [
    {"Id": "summer", "Name": "SUMMER DIESEL"},
    {"Id": "winter", "Name": "WINTER DIESEL", "PriceMultiplier": 1.2}
  ]
}
```

The chosen option's `Name` is on the screen and the receipt, and its `PriceMultiplier` comes on top of the terminal's. It can't be changed while something is in the basket. In code, `Api.OptionChanged` tells you about a change, `terminal.Option` is the current one, `terminal.Choose(option, out reason)` turns it for you, and `TerminalDef.Refuse` can lock an option behind a license.

For full control, or for the game's own terminals, add a knob yourself:

```csharp
TerminalKnob knob = null;
knob = ServiceAPI.Api.AddKnob(module, station.pitstop, turn => {      // 1 or -1 for each notch
    if (!Next(turn)) knob.Refuse("NOTHING ELSE");                             // error sound, and the text on the screen
});
```

`Api.AddOutlet(module, Components.DieselOutlet)` gives a terminal a hose of its own, `Api.CreateTankSelector` makes a tank selector for a station that isn't a built stop, and `Api.UseTankSelectors` with `LiveStop.TankSelector` puts them on built stops. `Api.GetKnob(module)` returns the knob a terminal already has. Grade knobs are not added to a terminal that already has one.

### From code

```csharp
ServiceAPI.Api.RegisterTerminal(new TerminalDef { Id = "mymod.farm-diesel", Name = "FARM DIESEL", Resource = "Fuel", Price = 9000,
    Built = t => t.Module.chingSound = myClip });      // runs on every new copy before it is switched on
ServiceAPI.Api.RegisterTerminalSet(...);
ServiceAPI.Api.RegisterStop(new StopDef { ... });
ServiceAPI.Api.RemoveStop("mymod.farm");
ServiceAPI.Api.StopBuilt += stop => { /* stop.Root, stop.Station, stop.Register, stop.Terminals */ };
```

`Api.GetStopStatus(id)` says whether a stop is built, or why not. `Api.GetStopOf(station)` tells a built stop from the game's own. Stops can be registered at any time.

## Layout

By itself ServiceAPI lays everything out plainly: terminals side by side in their order, and each fuel pump beside them. To group terminals or put the pumps elsewhere, derive from `StopLayout`, override what you need and set it from your mod's Load:

```csharp
class MyLayout : StopLayout
{
    // Built stops: half a terminal of space between repairs and fuels.
    public override float Space(TerminalDef left, TerminalDef right) => left.Section != right.Section ? .5f : 0;

    // The game's own service points: sand first, with a space after it.
    public override void ArrangeRow(PitStopStation station, List<RowTerminal> row)
    {
        int sand = row.FindIndex(t => t.Resource == ResourceType.Sand);
        if (sand < 0) return;
        var t = row[sand]; row.RemoveAt(sand); row.Insert(0, t);
        if (row.Count > 1) row[1].SpaceBefore = .5f;
    }

    // Both: fuel pumps across the track, 0.6 m apart, or up to 3 m along it if there is no room.
    public override IEnumerable<Place[]> PlacePumps(PumpRow pumps)
    {
        foreach (var shift in new[] { 0f, 1, -1, 2, -2, 3, -3 }) yield return pumps.Across(.6f, shift);
    }
}

Api.StopLayout = new MyLayout();
```

- Spaces are in terminal widths, 0 to 20.
- `PlacePumps` returns places to try, best first, each with one `Place` per pump in the order of their terminals. ServiceAPI uses the first where every pump is clear of tracks, buildings and models, and keeps the pumps beside their terminals if there is none. `Across` is ready-made; any other places work too. They are in the same frame as a part's `At` and `Turn`.
- `ArrangeRow` has to keep every terminal in the list once. `Added` marks the cabinet of a new fuel group.
- A part with an `At` of its own stays there whatever the layout says.
- There is one layout at a time, and the last mod to set it wins. BetterFuels sets one. `null` goes back to the plain one. If a layout throws or returns something unusable, the log says so and the plain one is used.

## Grades and stock on your stops

Built stops work like the game's own. Fuel grades, their knobs and a mod's yard stock follow the nearest yard, and a new fuel group's cabinet is only added at the game's yards.
