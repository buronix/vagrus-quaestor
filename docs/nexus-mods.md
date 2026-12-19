# Vagrus Quaestor

## Short description

Build and save trade itineraries, compare resale opportunities, plan cargo purchases and sales, and keep faction deliveries and Journal objectives in view along your journey. Quaestor combines Cursus and Quaestorium with the game's own market and mission controls.

## Full description

Manage your commerce across the Riven Realms with **Vagrus Quaestor**. Build a route through discovered settlements, evaluate trade opportunities along it, and track the available space on your comitatus.

[Nexus Mods listing](https://www.nexusmods.com/vagrustherivenrealms/mods/29) · [GitHub repository and illustrated README](https://github.com/buronix/vagrus-quaestor) · [Version 0.2.0 and release verification](https://github.com/buronix/vagrus-quaestor/releases/tag/v0.2.0)

**Cursus** is the route editor. Create and save named routes, reorder stops, use recurring loops, see estimated travel time and follow your campaign progress. Switch itineraries whenever your plans change.

![Choose a settlement to add to your itinerary](../assets/screenshots/cursus-choose-market.png)

*Choose a settlement to add to your itinerary.*

![Switch between saved itineraries](../assets/screenshots/cursus-selector.png)

*Switch between saved itineraries.*

![Save the current itinerary under a new name](../assets/screenshots/cursus-save-as.png)

*Save the current itinerary under a new name.*

![Select, copy or delete saved itineraries](../assets/screenshots/cursus-manage.png)

*Select, copy or delete saved itineraries.*

**Tabula** recommends purchases, sales and faction deliveries along your route, with estimated costs and profits, projected cash and cargo capacity. It compares ways to reuse the same cargo space across successive markets and can profitably fill partial stacks already on board. Click Buy or Sell to open the game's native quantity selector with the recommended amount. Review the actual price, adjust the quantity, and confirm or cancel using the familiar game controls.

![Tabula combines trade recommendations, planned deliveries and projected cargo and cash balances](../assets/screenshots/tabula.png)

*Tabula combines trade recommendations, planned deliveries and projected cargo and cash balances.*

![Select a recommended sale in Tabula](../assets/screenshots/tabula-sell-action.png)

*Select a recommended sale in Tabula.*

![Adjust the quantity and confirm or cancel the sale using the native game selector](../assets/screenshots/native-sale-selector.png)

*Adjust the quantity and confirm or cancel the sale using the native game selector.*

**Market** lists local goods and compares recorded resale prices across the route. Browse Best Deals, explore individual goods, view stock and price age, and filter by destination.

![Best Deals across the entire Cursus, ranked by estimated profit per cargo slot](../assets/screenshots/market-best-deals.png)

*Best Deals across the entire Cursus, ranked by estimated profit per cargo slot.*

![Compare recorded resale prices, margins and travel distances for Luxury Wine](../assets/screenshots/market-comparison.png)

*Compare recorded resale prices, margins and travel distances for Luxury Wine.*

![Limit Best Deals to a specific destination, such as Crystal](../assets/screenshots/market-destination-filter.png)

*Limit Best Deals to a specific destination, such as Crystal.*

**Faction Missions** organizes transport offers and accepted deliveries by destination, highlights deadline risks and cargo requirements, and lets you use the native faction mission actions and Resourcefulness refresh when available.

![Faction transport offers grouped by destination, with estimated arrival and deadline warnings](../assets/screenshots/faction-missions.png)

*Faction transport offers grouped by destination, with estimated arrival and deadline warnings.*

Accept recommended faction deliveries directly from Tabula or browse available offers in Faction Missions. The game's native confirmation prompts are preserved, including the contraband warning when a delivery involves contraband.

![Accept a recommended faction delivery directly from Tabula](../assets/screenshots/tabula-faction-accept.png)

*Accept a recommended faction delivery directly from Tabula.*

![The game's native contraband warning appears before accepting a delivery involving contraband](../assets/screenshots/native-contraband-warning.png)

*The game's native contraband warning appears before accepting a delivery involving contraband.*

**Missions** groups active Journal objectives by the relevant settlements and links back to the original Journal.

![Journal objectives grouped by settlement, including destinations outside the current route](../assets/screenshots/missions.png)

*Journal objectives grouped by settlement, including destinations outside the current route.*

**Optional [Dux integration](https://www.nexusmods.com/vagrustherivenrealms/mods/28)** sends the next Cursus destination to Dux 0.7.1 or later once on departure when enabled.

### Requirements and installation

Install [Vagrus Mod Framework](https://www.nexusmods.com/vagrustherivenrealms/mods/4) 1.38.1 or later, launch Vagrus once, close the game, and extract the release ZIP next to Vagrus.exe. Open the Cursus and Quaestorium HUD icons in a campaign. The optional [Mod Configuration Menu](https://www.nexusmods.com/vagrustherivenrealms/mods/5) provides the Dux integration setting. The supported build is Windows x64 with BepInEx 6 for Unity IL2CPP.

Trade estimates use observed historical prices and projected stock. Confirm the actual market offer on arrival. The mod stores route information in its own local data directory alongside independent native saves.

### Source and release verification

The ZIP contains the matching C# source and build instructions. The GitHub release links the exact source tag/commit and publishes the ZIP and DLL SHA-256 checksums.

- [vagrus-quaestor-0.2.0.zip — 0/67 detections](https://www.virustotal.com/gui/file/43c77eceda97afcdaf7219059b7ac611d27086e8d8b794a55233cc3fc94d708f)
- [VagrusQuaestor.dll (0.2.0) — 0/69 detections](https://www.virustotal.com/gui/file/8a50b86f140c3a86245bcabdc9335bbd93e48b687020095ffde178f26408af0a)

### Credits and license

Thanks to Lost Pilgrims Studio, Krugmods, and the BepInEx, HarmonyX and Il2CppInterop contributors. Quaestor is released under [GPL-3.0](https://github.com/buronix/vagrus-quaestor/blob/main/LICENSE). See the [third-party notices](https://github.com/buronix/vagrus-quaestor/blob/main/THIRD-PARTY-NOTICES.md). OpenAI Codex assisted with the C# implementation and listing text under the direction of buronix. Buronix tests the mod in-game and supplied the AI-assisted promotional artwork.
