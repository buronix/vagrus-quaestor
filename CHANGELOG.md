# Changelog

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
