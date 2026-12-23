**BetterFuelsApi • For Derail Valley Build 99**  
***This is a developer API. Install it if another mod lists it as a requirement.***  
***Please report mod-related issues to the mod author.***

**What this Mod Does**

BetterFuelsApi lets mod developers add custom fuels, fuel tanks and service points to Derail Valley. For example, a locomotive mod could introduce an oil-fired steam engine, give it a working fuel tank and let you fill it at a custom pump using the familiar green service terminals.

Developers can reuse the original hoses, coal funnels, water pipes and charging cables or supply their own models and controls. They can also set prices, require licenses and adjust how much energy a fuel stores, when it ignites and how quickly it burns. A higher-priced grade might last longer under the same load or deliver more power at full throttle.

**New in 0.3.0**

Extra grades no longer need their own cabinets. Each original terminal gets a selector knob to the right of its lever. Turn it to choose the standard resource or one of the grades sold at that yard, then fill with the same hose as usual. Fuels in a new group, such as fuel oil, get their own cabinet next to the original terminals. Engines sound different on different fuels: weaker fuels run deeper and louder, stronger ones higher and smoother, and a fuel can set its own engine sound. Fuels can also bring fill and drain sounds, and the radio drain plays the steam locomotives' blowdown sound.

**New in 0.2.4**

Mods can add a FUEL DRAIN mode to the comms radio. Point at a locomotive or tender, press to select it, choose a tank with the radio's arrow buttons and hold the trigger to drain it. Extra grade cabinets now line up with the original cabinets at both ends of the row, and the register and hose move aside to make room.

**New in 0.2.3**

Developers can place a separate green cabinet for a specific grade at selected yards. It uses the service point's existing equipment, vehicle selector and register. Mods can also enable zero-value drain orders. Canceling the order leaves the tank untouched.

**New in 0.2.2**

Locomotive authors can request a shared oil supply, an independent hydraulic reservoir or automatic fallback. Dependent mods can add service oils with different prices, useful life and license rules through a single existing oil terminal.

**Shared terminals**

Mods can offer several fuel grades through one existing hose or coal funnel. The original fuel stays available. The dependent mod supplies the grade selector.

**What to Expect In-Game**

Installing BetterFuelsApi by itself leaves the game unchanged. It adds no fuels, stations, menus, tools or controls for players. The mods that use it decide which vehicles support each fuel, where you can buy it and how you use it.

**How to Install**

- Install [**Unity Mod Manager**](https://www.nexusmods.com/site/mods/21) for Derail Valley.

- Install Service Terminal API 0.1.0 or later. BetterFuelsApi does not load without it from version 0.3.0 on.
- Drag the BetterFuelsApi UMM archive into the Mods tab.
- Install the mod that requires BetterFuelsApi and follow that mod's instructions.

**For Mod Developers**

The source download includes the C# API, a sample mod, fuel and engine definitions, a custom pump example and a Unity Editor tool for building equipment bundles. Start with the creator guide in the SDK folder.

**Upgrading from v0.1.0**

Version 0.2.0 removes the in-game editor and automatic pack loading. Files in the old Packs folder are ignored. Back up any custom definitions and saves before upgrading. A dependent mod must register those definitions for them to work again.
