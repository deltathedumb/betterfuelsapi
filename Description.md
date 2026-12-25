**ServiceAPI • For Derail Valley Build 99**  
***This is a developer API. Install it if another mod lists it as a requirement.***  
***Please report mod-related issues to the mod author.***

**0.3.0 is slightly untested.** It passes its automated checks, but not everything has been tried in the game yet. Back up your save before updating, and please report anything odd.

**What this Mod Does**

ServiceAPI lets mod developers add custom fuels, fuel tanks and service points to Derail Valley. For example, a locomotive mod could introduce an oil-fired steam engine, give it a working fuel tank and let you fill it at a custom pump using the familiar green service terminals.

Developers can reuse the original hoses, coal funnels, water pipes and charging cables or supply their own models and controls. They can also set prices, require licenses and adjust how much energy a fuel stores, when it ignites and how quickly it burns. A higher-priced grade might last longer under the same load or deliver more power at full throttle.

**Build your own service stops**

ServiceAPI also has a terminal builder. Turn it on in the settings, pick SERVICE STOPS on the comms radio and aim at a straight piece of track. Add the terminals you want, each for a price, and move every part where you like it. The game's own service stops can be edited the same way and put back as they were. The cost follows the difficulty, and building is off until you turn it on.

**New in 0.3.0**

- BetterFuelsApi and Service Terminal API are now one mod, ServiceAPI.
- Each original terminal gets a selector knob to the right of its lever for the fuel grades sold at that yard. Extra grades no longer need cabinets of their own.
- Fuels in a new group, such as fuel oil, get their own terminal and hose.
- Fuels change how engines run and sound.
- Sand grades change how much grip the sander adds and how fast it uses sand.
- Holding a terminal's lever in reverse drains the tank.
- Mods can limit yards to a stock of each grade.
- Mods can change the icon on top of a terminal.
- Custom Car Loader cars can bring their own fuels and tanks.

**Shared terminals**

Mods can offer several fuel grades through one existing hose or coal funnel. The original fuel stays available. A knob beside the lever switches between them.

**What to Expect In-Game**

ServiceAPI by itself adds no fuels. All it brings is its settings page and the terminal builder, which is off until you turn it on. The mods that use it decide which vehicles support each fuel, where you can buy it and how you use it.

**How to Install**

- Install [**Unity Mod Manager**](https://www.nexusmods.com/site/mods/21) for Derail Valley.

- Remove the BetterFuelsApi folder from Mods if you have it. ServiceAPI replaces it and does not load beside it.
- Drag the ServiceAPI UMM archive into the Mods tab.
- Install the mod that requires ServiceAPI and follow that mod's instructions.

**For Mod Developers**

The source download includes the C# API, a sample mod, fuel and engine definitions, a custom pump example and a Unity Editor tool for building equipment bundles. Start with the two guides in the SDK folder, one for fuels and one for service stops.

**Upgrading from BetterFuelsApi**

Saves carry over. Mods made for BetterFuelsApi 0.2.x need an update from their author before they work with ServiceAPI.
