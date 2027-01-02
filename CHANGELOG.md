# Changelog

## 0.6.1

- Fix Tabula estimates with Wholesale Deals enabled. Use per-unit quotes for local sales, purchases and provisions, including partial stacks.

## 0.6.0

### Conciliator

- Add the optional Conciliator tab to Quaestorium. Enable **Cheat: Conciliator** in the Mod Configuration Menu. It starts off and applies live. The tab shows current reputation and standing for factions available in the campaign and links to their native Journal entries.
- Pay 50 Bross for up to 100 reputation with a selected faction. The tooltip and confirmation disclose the exact gain near the cap. Confirming the bribe changes gameplay and the next save records it. The standing and native treasury display refresh after the purchase.

### Missions and Tabula

- Show a read-only countdown for active Journal objectives with a scheduled completion, such as waiting for a survey or an item to be crafted. The countdown is orange above seven days and green at seven or fewer. It appears independently of the optional deadline controls.
- Tabula can fill an unused departure cargo slot with a profitable purchase that sells by the first planned buying stop. It replays the full itinerary to preserve existing orders and faction deliveries.

## 0.5.0

### Missions

- Resolve more active Journal objectives to their named destinations, including rescues, inquiries, petitions and returns. Read follow-up directions, chapter venues and locations named through local contacts. Harvek's Chapter 2 rescue now appears under Fort Viridium.
- List multiple destinations for the same objective and label explicit alternatives. Keep related instructions together and group broad searches by area. Distinguish places where goods are acquired from places where they are delivered.
- Enable **Missions Show Deadlines** in the Mod Configuration Menu to see confirmed expiration timers. The setting is off by default. Deadlines are green above 30 days, amber from 8 to 30 days and red at 7 days or fewer. Story wait timers remain outside this feature.
- Use **Extend +30d** beside the compact **Open Journal** button on an eligible mission. Confirming the extension changes gameplay for the selected mission, and the next game save records the new deadline.

### Tabula and Market

- Compare keeping cargo space available with buying extra units at departure, taking subsequent sales and purchases into account.
- Use confirmed trade prices and quantities to avoid loss-making or break-even reversals during the same visit, retain the remainder of partial purchases and avoid repeating completed purchases at the same or a higher price. Required supplies and contract deliveries remain available.
- Restore the visit's confirmed trades when reloading a save through Quaestor's external checkpoint. The trade history for a visit expires after travel or a change of day.

## 0.4.0

- Group Journal objectives by discovered named points of interest, including towers, ruins, forts and other map locations outside Cursus.
- Recognize more objective wording, including escorting and performing an action at a location, and show objectives outside Cursus under their resolved locations.
- Add **Turn In** and **Turn In all** to Faction Missions for accepted contracts at the destination settlement. Batch delivery selects a feasible combination that maximizes total faction reputation and rechecks eligibility and remaining cargo after each native delivery.
- Consolidate opposing purchases and sales of the same product during a single visit in Tabula when retaining the shared units preserves cargo and maintains or improves the complete route's estimated proceeds. Recalculate quantities, cash, cargo and later sales across the itinerary.
- Keep goods artwork visible across native market and journal view changes in Tabula, Market and Faction Missions.
- Fit the faction delivery and saved-route Copy buttons to their labels, and use the standard Cursus delete icon proportions in Manage Cursus.
- Include discovered points of interest and resolved locations in the optional Missions diagnostic snapshot.
- Correct the Vagrus Mod Framework link in the Nexus listing credits.

## 0.3.0

- Organise the C# source around itinerary state, commerce planning, interface features and optional diagnostics.
- Document game integration, planner and persistence contracts, and use descriptive diagnostic callback parameters.
- Distribute a manual-install archive containing the plugin, native menu payload, matching source and shared documentation. Keep build and installation scripts in the source repository.
- Expand the player guide with drag-and-drop itinerary editing, existing campaign compatibility and diagnostics.

## 0.2.0

- First public release of Vagrus Quaestor.
- Build, save, copy and switch named Cursus itineraries, with route progress restored alongside native saves.
- Plan purchases, sales, cargo reuse, supplies and faction deliveries in Tabula.
- Compare local stock and historical resale prices across the route in Market.
- Review available transport missions and accepted deliveries in Faction Missions.
- Group active Journal objectives by relevant destinations in Missions.
- Optional Dux integration updates the next route destination once on departure.
- Enable the commerce interface by default; detailed diagnostics remain opt-in.
