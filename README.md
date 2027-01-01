![Vagrus Quaestor banner](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/quaestor-banner.png)

# Vagrus Quaestor

Plan a trade route in **Vagrus – The Riven Realms** and get a personalised trading plan that recommends what to buy, where to sell, and which faction deliveries fit into your journey.

See which Journal objectives you can tackle at each stop. The optional **Missions Show Deadlines** setting shows how many days you have left and lets you add 30 days to an eligible mission.

*Quaestor*, inspired by the Roman magistrate entrusted with public finances. In the Riven Realms, every comitatus has its own treasury to manage. Quaestor brings that role to your caravan, helping you plan its commerce and make the most of each journey.

[Latest release](https://github.com/buronix/vagrus-quaestor/releases/latest) · [Nexus Mods](https://www.nexusmods.com/vagrustherivenrealms/mods/29)

## Getting started

Look in the upper-right corner of the campaign screen, just to the left of the calendar. The abacus opens **Quaestorium**, and the road icon immediately to its right opens **Cursus**.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-quaestorium-buttons.png" width="640" alt="Campaign HUD with the Quaestorium abacus on the left and the Cursus road icon on the right, beside the calendar">

1. Open **Cursus** using the road icon and create an itinerary of the settlements you want to visit.
2. Open **Quaestorium** using the abacus icon. Tabula turns that itinerary into a trade and delivery plan using your current cargo and treasury.
3. Follow the recommendations you like using the game's own controls. Browse Market for other deals, Faction Missions for transport contracts and Missions for your Journal objectives.

Quaestor uses your chosen itinerary and recalculates as your journey progresses. You remain in control of every trade and journey.

## Cursus — your itinerary

Build a route through discovered settlements, add stops at the beginning, end or next position, and track your progress along the journey. Drag and drop settlement rows or the Comitatus marker to change the travel order or your position in the itinerary, or use the arrow buttons. Save multiple itineraries, switch between them, copy existing routes and turn on Loop for recurring trade circuits. Cursus estimates movement and travel days between stops and advances as you travel.

<img src="https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus.png" width="480" alt="Cursus showing a saved route, current comitatus position and estimated travel days">

*A saved itinerary with your current position and the travel estimate for each leg.*

<details>
<summary>Adding settlements, saving and managing itineraries</summary>

![Choose a settlement to add to your itinerary](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-choose-market.png)

*Choose a settlement to add to your itinerary.*

![Switch between saved itineraries](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-selector.png)

*Switch between saved itineraries.*

![Save the current itinerary under a new name](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-save-as.png)

*Save the current itinerary under a new name.*

![Select, copy or delete saved itineraries](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-manage.png)

*Select, copy or delete saved itineraries.*

</details>

## Quaestorium — your commerce and missions

### Tabula

Tabula shows what to buy, sell or deliver at each upcoming stop, with estimated costs, profits, cash balances and free cargo slots. It takes departure supplies and faction delivery deadlines into account.

**How Tabula chooses a plan.** It starts with your cargo, available space, money and recorded market prices and stock. It compares different quantities, resale destinations and combinations of purchases and sales along the whole itinerary. A modest profit at an early market can be more worthwhile if the released cargo slot can earn again at later stops. Tabula also considers leaving room for a later opportunity or topping up a partial stack without using another slot. If a plan would buy and sell the same goods at one stop, Tabula can combine those transactions into the net quantity when retaining the goods maintains or improves the estimated route proceeds. It recommends a promising feasible plan based on estimated overall returns and cargo use. Older market observations carry some uncertainty, and actual prices and stock may change by the time you arrive.

Click Buy or Sell in Tabula at your current market to open the game's native quantity selector, prefilled with the recommended amount. Review the actual price, adjust the quantity, and confirm or cancel using the familiar game controls. The plan updates as you make trades or change the itinerary.

![Tabula combines trade recommendations, planned deliveries and projected cargo and cash balances](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/tabula.png)

*Tabula combines trade recommendations, planned deliveries and projected cargo and cash balances.*

<details>
<summary>Trading with the native quantity selector</summary>

![Select a recommended sale in Tabula](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/tabula-sell-action.png)

*Select a recommended sale in Tabula.*

![Adjust the quantity and confirm or cancel the sale using the native game selector](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/native-sale-selector.png)

*Adjust the quantity and confirm or cancel the sale using the native game selector.*

</details>

### Market

Compare local goods and current stock against prices previously observed in settlements on your route. Best Deals ranks resale opportunities by estimated margin. Open an individual good to compare destinations, price age, travel distance and expected margin for the available quantity. Filter by destination and use the native purchase selector when you decide to buy.

![Best Deals across the entire Cursus, ranked by estimated profit per cargo slot](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/market-best-deals.png)

*Best Deals across the entire Cursus, ranked by estimated profit per cargo slot.*

<details>
<summary>Price comparison and destination filtering</summary>

![Compare recorded resale prices, margins and travel distances for Luxury Wine](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/market-comparison.png)

*Compare recorded resale prices, margins and travel distances for Luxury Wine.*

![Limit Best Deals to a specific destination, such as Crystal](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/market-destination-filter.png)

*Limit Best Deals to a specific destination, such as Crystal.*

</details>

### Faction Missions

Review available transport offers and accepted deliveries in route order, with rewards, reputation, deadlines, cargo requirements and estimated travel time. Warnings highlight offers whose estimated arrival exceeds the deadline. Accept eligible offers and complete deliveries through the game. In Faction Missions, use Turn In on an eligible local contract or Turn In all to complete a feasible combination. Quaestor prioritizes total faction reputation and rechecks the remaining requirements after each native delivery. If the native Resourcefulness refresh is available, refresh the transport-offer board from Quaestorium.

![Faction transport offers grouped by destination, with estimated arrival and deadline warnings](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/faction-missions.png)

*Faction transport offers grouped by destination, with estimated arrival and deadline warnings.*

When accepting faction deliveries through Quaestorium, the game's native confirmation prompts are preserved, including the contraband warning when applicable.

<details>
<summary>Accepting a faction delivery and its contraband warning</summary>

![Accept a recommended faction delivery directly from Tabula](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/tabula-faction-accept.png)

*Accept a recommended faction delivery directly from Tabula.*

![The game's native contraband warning appears before accepting a delivery involving contraband](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/native-contraband-warning.png)

*The game's native contraband warning appears before accepting a delivery involving contraband.*

</details>

### Missions

Check the **Missions** tab before moving on to see which active Journal objectives you can tackle at each stop. It also lists known destinations outside your route, including towers, ruins and forts. If you have to pick something up in one place and deliver it in another, each step appears where it belongs. Alternative destinations are marked, and broad searches are grouped by area. Use **Open Journal** to read the full objective.

**Wait for X days** appears when the game has scheduled an active objective to finish after a wait. The countdown is orange above seven days and green at seven days or fewer. It appears automatically and is read-only.

![Journal objectives grouped by settlement, including destinations outside the current route](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/missions.png)

*Journal objectives grouped by settlement, including destinations outside the current route.*

**Missions Show Deadlines** is an optional setting for missions that can expire. Turn it on when you want to check how much time is left before deciding whether to make a detour.

<details>
<summary>Missions Show Deadlines and Extend +30d (contains a quest spoiler)</summary>

1. **Turn it on.** With the Mod Configuration Menu installed, go to **Options → Mods → Vagrus Quaestor** and enable **Missions Show Deadlines**. The setting is off by default.
2. **Read the countdown in Missions.** A row like **Due in 11d** means the mission has 11 in-game days left. The label is green above 30 days, amber from 8 to 30 and red at 7 days or fewer.
3. **Choose whether to extend it.** On an eligible row, **Extend +30d** sits beside **Open Journal**. Confirming it **changes gameplay** by giving that mission 30 more in-game days before it expires. A story wait, such as waiting for armour to be forged, keeps its own timing. Your next game save records the extension.

![Missions tab highlighting an amber Due in 11d countdown and the Extend +30d button beside Open Journal](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/missions-deadlines.png)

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

## Optional Dux integration

With [Vagrus Dux](https://github.com/buronix/vagrus-dux) 0.7.1 or later installed, enable Dux integration in **Options → Mods → Vagrus Quaestor** using the optional [Mod Configuration Menu](https://www.nexusmods.com/vagrustherivenrealms/mods/5). When you leave a settlement, Cursus can send the next scheduled destination to Dux once. You can still choose a different destination during travel.

## Requirements and installation

- Vagrus – The Riven Realms and [Vagrus Mod Framework](https://www.nexusmods.com/vagrustherivenrealms/mods/4) 1.39.5 or later by Krugmods.
- Windows x64, BepInEx 6 for Unity IL2CPP as provided by the supported framework setup.
- Optional: Mod Configuration Menu and Dux.

1. Install or update to Vagrus Mod Framework 1.39.5 or later. Launch Vagrus once and wait at the main menu if BepInEx is generating its interop assemblies.
2. Close Vagrus.
3. Download the latest release ZIP and extract it next to `Vagrus.exe`.
4. Load a campaign and use the road and abacus icons on the HUD to open Cursus and Quaestorium.

Market prices and distant stock are estimates drawn from observed game data. Confirm current quotes and delivery conditions as you arrive.

### Existing campaigns and uninstallation

You can install, update or remove Quaestor between game sessions in an existing campaign. Quaestor saves named itineraries and route checkpoints separately under `BepInEx/quaestor/`. It reads the native save's identity to associate the corresponding checkpoint. Installing or uninstalling the mod does not modify the native save format or its contents. Vagrus saves confirmed campaign actions, including bribes and deadline extensions, with the rest of the campaign.

To uninstall, close the game and remove `BepInEx/plugins/VagrusQuaestor/` and `Mods/VagrusQuaestor/`. Continue your existing campaign normally. Retain the separate `BepInEx/quaestor/` directory to recover your routes if you install the mod again.

On Linux and Steam Deck, use the Windows build through Proton with the framework launch options. Quaestor has been tested on Windows; in-game Proton testing is pending.

## Build and verification

Install the [.NET SDK 6.0.428](https://dotnet.microsoft.com/en-us/download/dotnet/6.0) and generate the interop assemblies with your local game installation. From the repository root or the bundled src directory, build against your local game references.

```powershell
dotnet build src/Quaestor/Quaestor.csproj -c Release "-p:VagrusGameDir=C:\Steam\steamapps\common\Vagrus - The Riven Realms"
```

To build and package from the source repository, run:

```powershell
./scripts/Build.ps1 -GamePath "C:\Steam\steamapps\common\Vagrus - The Riven Realms"
```

On Linux, use `bash scripts/build.sh <game directory>`. The ZIP is written to `dist/`. The direct .NET build command above also works with the bundled source. The build and installation scripts are maintained in the GitHub repository.

Each GitHub release includes its exact SHA-256 checksums, source commit and VirusTotal reports for the ZIP and DLL. The bundled `SOURCE.txt` identifies the corresponding source tag and commit.

## Troubleshooting and diagnostics

For a reproducible problem, note your current settlement, Cursus, what you expected and what happened. Enable only the relevant settings in the `[Trace]` section of `BepInEx/config/local.vagrus.quaestor.cfg` with the game closed, then restart Vagrus and reproduce the issue. All diagnostics are optional and off by default.

| Setting | Evidence and output |
| --- | --- |
| `TabulaSnapshot = true` | `BepInEx/quaestor/tabula-last.json`, last computed plan and its inputs |
| `TabulaTiming = true` | BepInEx log, calculation and display timings |
| `MissionsSnapshot = true` | `BepInEx/quaestor/missions-last.json`, Journal objectives and matched locations |
| `Enabled = true` | `BepInEx/quaestor/sessions/`, observations of market and campaign events |

Report reproducible issues through [GitHub Issues](https://github.com/buronix/vagrus-quaestor/issues). Include the relevant log or snapshot if useful. These files stay local and may contain campaign information.

## Project structure

The C# plugin is built with .NET 6 against the game's local IL2CPP interop assemblies. The source is organised around the following responsibilities.

| Location | Responsibility |
| --- | --- |
| [TradeDiagnostics.cs](https://github.com/buronix/vagrus-quaestor/blob/main/src/Quaestor/Diagnostics/TradeDiagnostics.cs) and its partial files | BepInEx entry point, configuration and opt-in native observations |
| [InterfacePreview.cs](https://github.com/buronix/vagrus-quaestor/blob/main/src/Quaestor/Interface/InterfacePreview.cs) and its partial files | Cursus and Quaestorium windows, game hooks and native actions |
| [CursusLibrary.cs](https://github.com/buronix/vagrus-quaestor/blob/main/src/Quaestor/Cursus/CursusLibrary.cs), [CursusProgress.cs](https://github.com/buronix/vagrus-quaestor/blob/main/src/Quaestor/Cursus/CursusProgress.cs) and [RouteCheckpointStore.cs](https://github.com/buronix/vagrus-quaestor/blob/main/src/Quaestor/Cursus/RouteCheckpointStore.cs) | Named itineraries, route progress and save association |
| [MarketBrowse.cs](https://github.com/buronix/vagrus-quaestor/blob/main/src/Quaestor/Planning/MarketBrowse.cs) and [TradePlanner.Circuit.cs](https://github.com/buronix/vagrus-quaestor/blob/main/src/Quaestor/Planning/TradePlanner.Circuit.cs) | Market comparisons and itinerary planning on managed snapshots |
| [SlotReuse](https://github.com/buronix/vagrus-quaestor/tree/main/src/Quaestor/Planning/SlotReuse) and other TradePlanner partial files | Alternative trade sequences, cargo reuse and replay validation |
| [MissionObjectiveText.cs](https://github.com/buronix/vagrus-quaestor/blob/main/src/Quaestor/Interface/Missions/MissionObjectiveText.cs) | Journal objective text and location matching |
| [Mods/VagrusQuaestor](https://github.com/buronix/vagrus-quaestor/tree/main/Mods/VagrusQuaestor) and [scripts](https://github.com/buronix/vagrus-quaestor/tree/main/scripts) | Mod Configuration Menu support, build, install and verification scripts |

## Credits and license

Thanks to Lost Pilgrims Studio for Vagrus, Krugmods for Vagrus Mod Framework and the Mod Configuration Menu, and the BepInEx, HarmonyX and Il2CppInterop contributors.

Quaestor is unofficial and licensed under GPL-3.0. See LICENSE and THIRD-PARTY-NOTICES for details. OpenAI Codex assisted with the C# implementation under the direction of buronix. Buronix tests the mod in-game and supplied the promotional artwork.
