# Vagrus Quaestor

## Short description

Build a caravan route, find trades and faction deliveries that fit it, and see where Journal objectives lead. Turn on Missions Show Deadlines in the Mod Configuration Menu to see which missions are about to expire and add 30 days if needed.

## Full description

The Roman quaestor managed public finances. In the Riven Realms, that work starts with your own caravan. Pick the settlements you want to visit and Quaestor uses your itinerary to suggest trades and deliveries, compare market prices and show which Journal objectives you can tackle along the way.

Use the optional **Missions Show Deadlines** setting to see how much time you have left on missions that can expire, and add 30 days to an eligible mission when you need more time.

[Nexus Mods](https://www.nexusmods.com/vagrustherivenrealms/mods/29) · [GitHub repository and illustrated README](https://github.com/buronix/vagrus-quaestor) · [Latest release](https://github.com/buronix/vagrus-quaestor/releases/latest)

### How to use it

Look in the upper-right corner of the campaign screen, just to the left of the calendar. The abacus opens **Quaestorium**, and the road icon immediately to its right opens **Cursus**.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-quaestorium-buttons.png" width="640" alt="Campaign HUD with the Quaestorium abacus on the left and the Cursus road icon on the right, beside the calendar">

1. Open Cursus using the road icon and create an itinerary of the settlements you want to visit.
2. Open Quaestorium using the abacus icon. Tabula turns your itinerary into a trade and delivery plan using your current cargo and treasury.
3. Follow the recommendations you like using the game's native controls, or browse the other tabs for deals and missions.

You remain in control of every trade and journey.

### Cursus — your itinerary

Build a route through discovered settlements and see estimated movement and travel days for each leg. Drag and drop settlement rows or the Comitatus marker to change the travel order or your position in the itinerary, or use the arrow buttons. Save named routes, switch or copy them and turn on Loop for recurring circuits. Cursus tracks your current position and restores your itinerary and progress alongside native saves.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus.png" width="480" alt="A saved itinerary with your current position and the travel estimate for each leg">

*A saved itinerary with your current position and the travel estimate for each leg.*

<details>
<summary>Adding and managing itineraries</summary>

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-choose-market.png" width="800" alt="Choose a settlement to add to your itinerary">

*Choose a settlement to add to your itinerary.*

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-selector.png" width="550" alt="Switch between saved itineraries">

*Switch between saved itineraries.*

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-save-as.png" width="800" alt="Save the current itinerary under a new name">

*Save the current itinerary under a new name.*

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-manage.png" width="800" alt="Select, copy or delete saved itineraries">

*Select, copy or delete saved itineraries.*

</details>

### Quaestorium — Tabula

Tabula recommends what to buy, sell or deliver at each upcoming stop, including estimated costs, profits, cash balances and free cargo slots. It takes departure supplies and faction delivery deadlines into account.

How does it decide? Tabula starts with your cargo, available space, money and recorded market prices and stock. It compares different quantities, resale destinations and combinations of purchases and sales along your itinerary. Selling earlier for a little less may free a cargo slot that can earn money again further along the route. It can also leave room for a later opportunity or fill a partial stack without using another slot. If a plan would buy and sell the same goods at one stop, Tabula can combine those transactions into the net quantity when retaining the goods maintains or improves the estimated route proceeds. It recommends a promising feasible plan based on estimated overall returns and cargo use. Older market observations carry some uncertainty, and actual prices and stock may change by the time you arrive.

Click Buy or Sell at the current market to open the game's native quantity selector, prefilled with the recommended amount. Review the actual price, adjust the quantity, and confirm or cancel using the familiar controls. The plan updates as you make trades or change the itinerary.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/tabula.png" width="800" alt="Tabula combines trade recommendations, planned deliveries and projected cash and cargo balances">

*Tabula combines trade recommendations, planned deliveries and projected cash and cargo balances.*

<details>
<summary>Using the native quantity selector</summary>

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/tabula-sell-action.png" width="800" alt="Select a recommended sale in Tabula">

*Select a recommended sale in Tabula.*

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/native-sale-selector.png" width="480" alt="Adjust the quantity and confirm or cancel using the native game selector">

*Adjust the quantity and confirm or cancel using the native game selector.*

</details>

### Market — find your own deals

Compare local goods and current stock with recorded resale prices along your itinerary. Best Deals ranks offers by estimated profit per cargo slot. Select a good to compare prices, age, distance and margins, or filter by a specific destination. The native purchase selector is available when you choose to buy.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/market-best-deals.png" width="800" alt="Best Deals across the entire Cursus">

*Best Deals across the entire Cursus.*

<details>
<summary>Individual prices and destination filtering</summary>

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/market-comparison.png" width="800" alt="Compare recorded resale prices, margins and travel distances for Luxury Wine">

*Compare recorded resale prices, margins and travel distances for Luxury Wine.*

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/market-destination-filter.png" width="800" alt="Limit Best Deals to a specific destination, such as Crystal">

*Limit Best Deals to a specific destination, such as Crystal.*

</details>

### Faction Missions — transport contracts

Review transport offers and accepted deliveries in route order, with rewards, reputation, deadlines, cargo requirements and estimated arrival. Warnings highlight deadline risks. If the native Resourcefulness refresh is available, refresh the transport-offer board from Quaestorium.

At the destination settlement, use Turn In on an eligible accepted contract or Turn In all to complete a feasible combination. Quaestor prioritizes total faction reputation and rechecks the remaining requirements after each native delivery.

Tabula can recommend contracts that fit your route and remaining cargo space. Accept them directly in Tabula or browse the available offers in Faction Missions. The game's own confirmation prompts are preserved, including the warning when a delivery involves contraband.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/faction-missions.png" width="800" alt="Faction transport offers grouped by destination">

*Faction transport offers grouped by destination.*

<details>
<summary>Accepting faction deliveries and native warnings</summary>

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/tabula-faction-accept.png" width="800" alt="Accept a recommended faction delivery directly from Tabula">

*Accept a recommended faction delivery directly from Tabula.*

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/native-contraband-warning.png" width="540" alt="Native contraband warning before accepting a delivery">

*Native contraband warning before accepting a delivery.*

</details>

### Missions — Journal objectives

Check the **Missions** tab before moving on to see which active Journal objectives you can tackle at each stop. It also lists known destinations outside your route, including towers, ruins and forts. If you have to pick something up in one place and deliver it in another, each step appears where it belongs. Alternative destinations are marked, and broad searches are grouped by area. Use **Open Journal** to read the full objective.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/missions.png" width="800" alt="Journal objectives grouped by settlement">

*Journal objectives grouped by settlement.*

**Missions Show Deadlines** is an optional setting for missions that can expire. Turn it on when you want to check how much time is left before deciding whether to make a detour.

<details>
<summary>Missions Show Deadlines and Extend +30d (contains a quest spoiler)</summary>

1. **Turn it on.** With the Mod Configuration Menu installed, go to **Options → Mods → Vagrus Quaestor** and enable **Missions Show Deadlines**. The setting is off by default.
2. **Read the countdown in Missions.** A row like **Due in 11d** means the mission has 11 in-game days left. The label is green above 30 days, amber from 8 to 30 and red at 7 days or fewer.
3. **Choose whether to extend it.** On an eligible row, **Extend +30d** sits beside **Open Journal**. Confirming it **changes gameplay** by giving that mission 30 more in-game days before it expires. A story wait, such as waiting for armour to be forged, keeps its own timing. Your next game save records the extension.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/missions-deadlines.png" width="800" alt="Missions tab highlighting an amber Due in 11d countdown and the Extend +30d button beside Open Journal">

</details>

### Conciliator (cheat)

Available in Quaestor 0.6.0 and later.

Enable **Cheat: Conciliator** in **Options → Mods → Vagrus Quaestor** to show the leftmost tab in Quaestorium. The setting is off by default and changes immediately in-game. Check a faction’s current reputation and standing, or use **Faction Journal** to open its native entry.

**Bribe reputation** spends 50 Bross to raise reputation with the selected faction by up to 100. The tooltip and confirmation show the exact gain, including a smaller increase near the cap. This cheat changes gameplay. The next game save records the new balance and reputation. When factions are at war, raising your reputation with one will lower your reputation with its enemies.

<details>
<summary>Example and screenshots</summary>

In this example, paying 50 Bross raises Ahari reputation from −29 to +71. The confirmation shows the exact cost and gain before you pay.

![Conciliator faction list with current standing and the bribe tooltip](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/conciliator.png)

![Bribe confirmation showing the cost, reputation gain and gameplay warning](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/conciliator-confirm.png)

When factions are at war, raising your reputation with one will lower your reputation with its enemies

![Faction Journal showing Hollow Men at war with Sons of the Mountain and Wasteland Stalkers](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/conciliator-faction-wars.png)

</details>

### Optional Dux integration

With [Vagrus Dux](https://www.nexusmods.com/vagrustherivenrealms/mods/28) 0.7.1 or later installed, enable the optional integration in Options → Mods → Vagrus Quaestor using the [Vagrus Mod Configuration Menu](https://www.nexusmods.com/vagrustherivenrealms/mods/5). When you leave a settlement, Cursus can send the next scheduled destination to Dux once. You can still choose a different destination during travel.

### Requirements and installation

- **Required:** [Vagrus Mod Framework](https://www.nexusmods.com/vagrustherivenrealms/mods/4) 1.39.5 or later.
- **Optional:** [Vagrus Mod Configuration Menu](https://www.nexusmods.com/vagrustherivenrealms/mods/5) for in-game settings.
- **Optional:** [Vagrus Dux](https://www.nexusmods.com/vagrustherivenrealms/mods/28) 0.7.1 or later for automatic departure routing when enabled.

1. Install or update to Vagrus Mod Framework 1.39.5 or later. It supplies the BepInEx 6 Unity IL2CPP setup used by Quaestor.
2. Launch Vagrus once and wait at the main menu if BepInEx is generating its interop assemblies. Then close the game.
3. Extract the Quaestor ZIP next to Vagrus.exe.
4. Load a campaign and use the road and abacus HUD icons to open Cursus and Quaestorium.

You can install, update or uninstall Quaestor between game sessions in an existing campaign. It keeps its itineraries and route checkpoints separately under BepInEx/quaestor/ and reads the native save identity to associate checkpoints. Installation and removal leave native save files intact. Trades and missions confirmed through the native game controls are saved normally. To uninstall, close the game and remove BepInEx/plugins/VagrusQuaestor/ and Mods/VagrusQuaestor/. Continue your existing campaign normally. Retain the local route data under BepInEx/quaestor/ to recover routes if you reinstall.

On Linux or Steam Deck, use the Windows build through Proton with the framework's launch options. Quaestor has been tested on Windows. In-game Proton testing is pending.

### Source and release verification

The package includes the matching C# source and .NET SDK pin. SOURCE.txt identifies the source tag and commit. Each GitHub release contains its source commit, ZIP and DLL SHA-256 checksums, and corresponding VirusTotal reports.

If you encounter a problem, the [GitHub README](https://github.com/buronix/vagrus-quaestor#troubleshooting-and-diagnostics) explains how to collect optional local diagnostics and report it.

### Credits and license

Thanks to Lost Pilgrims Studio for Vagrus, Krugmods for [Vagrus Mod Framework](https://www.nexusmods.com/vagrustherivenrealms/mods/4) and [Vagrus Mod Configuration Menu](https://www.nexusmods.com/vagrustherivenrealms/mods/5), and the [BepInEx](https://github.com/BepInEx/BepInEx), [HarmonyX](https://github.com/BepInEx/HarmonyX) and [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop) contributors.

Quaestor is unofficial and licensed under the [GNU General Public License, version 3](https://github.com/buronix/vagrus-quaestor/blob/main/LICENSE). See the [third-party notices](https://github.com/buronix/vagrus-quaestor/blob/main/THIRD-PARTY-NOTICES.md).

**AI disclosure.** OpenAI Codex assisted with the C# implementation and listing text under buronix's direction. Buronix tests the mod in-game and supplied the AI-assisted promotional artwork.
