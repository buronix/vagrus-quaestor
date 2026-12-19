![Vagrus Quaestor banner](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/quaestor-banner.png)

# Vagrus Quaestor

A commerce and itinerary companion for **Vagrus – The Riven Realms**.

[GitHub Releases](https://github.com/buronix/vagrus-quaestor/releases) · [Nexus Mods](https://www.nexusmods.com/vagrustherivenrealms/mods/29) (listing awaiting publication)

Plan a trade route, compare prices along the journey, and make the most of the cargo space on your comitatus. Quaestor brings together your itinerary, market information and faction deliveries in two campaign windows.

## Cursus — your itinerary

Build a route through discovered settlements, add stops at the beginning, end or next position, reorder them and track your progress along the journey. Save multiple itineraries, switch between them, copy existing routes and turn on Loop for recurring trade circuits. Cursus estimates movement and travel days between stops and advances as you travel. Its route definitions and campaign progress persist alongside your native saves.

![Choose a settlement to add to your itinerary](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-choose-market.png)

*Choose a settlement to add to your itinerary.*

<details>
<summary>Saving and managing itineraries</summary>

![Switch between saved itineraries](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-selector.png)

*Switch between saved itineraries.*

![Save the current itinerary under a new name](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-save-as.png)

*Save the current itinerary under a new name.*

![Select, copy or delete saved itineraries](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/cursus-manage.png)

*Select, copy or delete saved itineraries.*

</details>

## Quaestorium — your commerce and missions

### Tabula

See a suggested trade plan for the upcoming itinerary. Recommendations compare the markets along your route, available goods and cargo space, estimated costs and profits, delivery commitments and opportunities to use the same space again at later stops. The table shows projected cash, cargo changes and free slots. Departure supplies are included when the next leg requires them.

Tabula can also recommend topping up an existing partial stack when profitable, as shown by the single Ceruleus Crystal purchase below, which fills a stack without using another cargo slot.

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

Review available transport offers and accepted deliveries in route order, with rewards, reputation, deadlines, cargo requirements and estimated travel time. Warnings highlight offers whose estimated arrival exceeds the deadline. Accept eligible offers and complete deliveries through the game. If the native Resourcefulness refresh is available, refresh the transport-offer board from Quaestorium.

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

See active Journal objectives grouped by the relevant settlements on your itinerary. Objectives spanning multiple settlements can appear at the locations they concern. Open the corresponding native Journal entry for details.

![Journal objectives grouped by settlement, including destinations outside the current route](https://raw.githubusercontent.com/buronix/vagrus-quaestor/main/assets/screenshots/missions.png)

*Journal objectives grouped by settlement, including destinations outside the current route.*

## Optional Dux integration

With [Vagrus Dux](https://github.com/buronix/vagrus-dux) 0.7.1 or later installed, enable Dux integration in **Options → Mods → Vagrus Quaestor** using the optional [Mod Configuration Menu](https://www.nexusmods.com/vagrustherivenrealms/mods/5). When you leave a settlement, Cursus can send the next scheduled destination to Dux once. You can still choose a different destination during travel.

## Requirements and installation

- Vagrus – The Riven Realms and [Vagrus Mod Framework](https://www.nexusmods.com/vagrustherivenrealms/mods/4) by Krugmods (tested setup 1.38.1).
- Windows x64, BepInEx 6 for Unity IL2CPP as provided by the supported framework setup.
- Optional: Mod Configuration Menu and Dux.

1. Install the framework following its instructions and launch Vagrus once to generate the interop assemblies.
2. Close Vagrus.
3. Download `vagrus-quaestor-<version>.zip` from [GitHub Releases](https://github.com/buronix/vagrus-quaestor/releases) and extract it next to `Vagrus.exe`.
4. Load a campaign and use the road and abacus icons on the HUD to open Cursus and Quaestorium.

Alternatively, run `Install-Quaestor.ps1 -GamePath <game directory>` or `bash install-quaestor.sh <game directory>` from the extracted archive.

Market prices and distant stock are estimates drawn from observed game data. Confirm current quotes and delivery conditions as you arrive. Quaestor stores its own routes and optional diagnostics under `BepInEx/quaestor/`. To uninstall, close the game and remove `BepInEx/plugins/VagrusQuaestor/` and `Mods/VagrusQuaestor/`. Retain the route data if you want to use it again. The native saves remain playable.

On Linux and Steam Deck, use the Windows build through Proton with the framework launch options. Quaestor has been tested on Windows; in-game Proton testing is pending.

## Build and verification

Install the [.NET SDK 6.0.428](https://dotnet.microsoft.com/en-us/download/dotnet/6.0) and generate the interop assemblies with your local game installation. From the repository root or the bundled src directory, build against your local game references.

```powershell
dotnet build src/Quaestor/Quaestor.csproj -c Release "-p:VagrusGameDir=C:\Steam\steamapps\common\Vagrus - The Riven Realms"
```

To build and package from the repository root or the bundled src directory, run:

```powershell
./scripts/Build.ps1 -GamePath "C:\Steam\steamapps\common\Vagrus - The Riven Realms"
```

On Linux, use `bash scripts/build.sh <game directory>`. The ZIP is written to `dist/`.

The public release notes contain the exact SHA-256 checksums of the ZIP and its embedded DLL. The included `SOURCE.txt` links to the source tag and commit. Verify the downloaded release against the matching report and checksum in its release notes.

| Version | Release archive | VirusTotal |
| --- | --- | --- |
| 0.2.0 | `vagrus-quaestor-0.2.0.zip` | [ZIP: 0/67 detections](https://www.virustotal.com/gui/file/43c77eceda97afcdaf7219059b7ac611d27086e8d8b794a55233cc3fc94d708f) · [DLL: 0/69 detections](https://www.virustotal.com/gui/file/8a50b86f140c3a86245bcabdc9335bbd93e48b687020095ffde178f26408af0a) |

## Optional diagnostics

Diagnostics are off by default. To help investigate a problem, enable the relevant flags in `BepInEx/config/local.vagrus.quaestor.cfg` with the game closed. `[Trace] Enabled = true` enables the optional commerce observations, and `TabulaTiming`, `TabulaSnapshot` and `MissionsSnapshot` enable their respective local reports. Restart Vagrus to apply changes. Trace files stay on the local installation and may contain campaign information.

## Credits and license

Thanks to Lost Pilgrims Studio for Vagrus, Krugmods for Vagrus Mod Framework and the Mod Configuration Menu, and the BepInEx, HarmonyX and Il2CppInterop contributors.

Quaestor is unofficial and licensed under GPL-3.0. See LICENSE and THIRD-PARTY-NOTICES for details. OpenAI Codex assisted with the C# implementation under the direction of buronix. Buronix tests the mod in-game and supplied the promotional artwork.
