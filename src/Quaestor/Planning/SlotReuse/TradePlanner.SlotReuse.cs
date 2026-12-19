using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    /**
        <summary>Alternative bounded circuit search that evaluates opportunities to reuse cargo space at later stops.</summary>
    */
    private static partial class SlotReuseSearch
    {
        // The local departure baskets are narrowed to the same width as the route search.

        private readonly record struct Reassignment(int FirstRowIndex, int FirstDestination, int SecondRowIndex, int SecondDestination,
            long ExpectedGain, long SavedMovement, long Uncertainty);
        private readonly record struct DepartureChange(string GoodsId, ResaleOption? Option, long Allowance, long MovementSaved, long QuotedLoss);
        private readonly record struct ChainLeg(PurchaseProbe Probe, int Units, ChainLegNode Tail);
        private sealed class ChainLegNode
        {
            internal ChainLegNode(ChainLeg leg) => Leg = leg;
            internal ChainLeg Leg { get; }
        }

        /**
            <summary>Runs the alternative complete itinerary search focused on cargo slot reuse.</summary>
        */
        internal static CircuitState PlanCircuit(CircuitInput input, CancellationToken cancellation,
            CircuitState prefix = null, int firstStop = 0)
        {
            var stops = input.Stops;
            var provisions = input.Provisions;
            var (start, mandatory, mainSlots) = PrepareDeparture(input);
            // The fixed departure plan has already chosen the sales needed to fund or fit Supplies.
            bool provisionsCovered = !provisions.NeedsProvisions || mandatory.Any(row => row.Buy is { Shortfall: 0 });
            var fixedRows = mandatory.ToLookup(row => row.StopIndex);
            string[] originalGoods = start.Saleable.Where(goods => goods.Value > 0).Select(goods => goods.Key).ToArray();
            var bestRemainingSale = RemainingSaleOutlets(stops, originalGoods, input.MarketStockLifetime);
            var purchases = new ResaleOption[stops.Count][][];
            for (int i = 0; i < stops.Count; i++)
                purchases[i] = provisionsCovered
                    ? PurchaseOptions(stops, i, input.MarketStockLifetime, cancellation).ToArray()
                    : Array.Empty<ResaleOption[]>();
            var probes = new List<PurchaseProbe>();
            for (int origin = 0; origin < purchases.Length; origin++)
            {
                if (purchases[origin].Length == 0) continue;
                var option = purchases[origin].Select(options => options
                        .OrderByDescending(option => option.RankedMargin(option.Product.ComparisonQuantity)).First())
                    .OrderByDescending(option => option.RankedMargin(option.Product.ComparisonQuantity)).First();
                probes.Add(new PurchaseProbe(origin, stops[origin].MarketId, stops[option.Destination].MarketId, option));
                foreach (var group in purchases[origin].Take(4))
                    foreach (var choice in new[] { group.MinBy(item => item.Destination),
                    group.MaxBy(item => item.RankedMargin(item.Product.UnitsForOneSlot)) }.Distinct())
                        if (choice != option) probes.Add(new PurchaseProbe(origin, stops[origin].MarketId, stops[choice.Destination].MarketId, choice));
            }

            CircuitState Search(bool deferLocalBuys = false, ResaleOption? earlierResale = null, TradeRow[] departure = null,
                ILookup<int, TradeRow> fixedSchedule = null) =>
                SearchCircuit(input, (prefix ?? start).Copy(), mainSlots, provisionsCovered, fixedRows, mandatory, originalGoods,
                    bestRemainingSale, purchases, probes, deferLocalBuys, earlierResale, cancellation, departure, fixedSchedule, firstStop);

            var best = Search();
            if (prefix != null) return best;
            bool hasLocalPurchase = HasLocalPurchase(best.Last);
            // Keep one early sale through the whole circuit so pruning cannot discard it before its slot can be reused.
            if (hasLocalPurchase && FindEarlierResale(best.Last, stops, purchases[0]) is { } alternative)
            {
                var earlier = Search(earlierResale: alternative.Option);
                if (earlier != null && (Outranks(earlier, best) ||
                    (earlier.SlotMovement < best.SlotMovement && best.RankedCash - earlier.RankedCash <= alternative.QuoteAllowance &&
                        HasLocalPurchase(earlier.Last, alternative.Option.Product.Id, alternative.Units))))
                    best = earlier;
            }
            if (purchases.Skip(1).Any(options => options.Length > 0) && hasLocalPurchase)
            {
                var deferred = Search(deferLocalBuys: true);
                if (Outranks(deferred, best)) best = deferred;
            }

            if (hasLocalPurchase)
            {
                var reference = best;
                var rows = new List<TradeRow>();
                for (var step = reference.Last; step != null; step = step.Previous)
                    if (step.Row.StopIndex == 0) rows.Add(step.Row);
                var changes = new List<DepartureChange>();
                foreach (var row in rows.Where(row => row.Purchase.HasValue))
                {
                    var old = row.Purchase.Value;
                    var options = purchases[0].First(group => group[0].Product.Id == row.GoodsId);
                    var planned = options.First(option => option.Destination == old.ResaleStopIndex);
                    foreach (var option in options.Where(option => option.Destination < planned.Destination && option.RankedMargin(row.Units) > 0))
                    {
                        long movementSaved = MovementBetween(stops, option.Destination, planned.Destination) * Stacks(row.Units, row.StackSize);
                        long allowance = Math.Max(planned.QuoteDiscount(row.Units), option.QuoteDiscount(row.Units));
                        changes.Add(new DepartureChange(row.GoodsId, option, allowance, movementSaved, planned.RankedProceeds(row.Units) - option.RankedProceeds(row.Units)));
                    }
                    changes.Add(new DepartureChange(row.GoodsId, null, 0,
                        MovementBetween(stops, 0, planned.Destination) * Stacks(row.Units, row.StackSize), old.RankedProfit ?? 0));
                }
                // Keep the search finite. Give both early-resale and leave-the-slot-empty its own trial.
                var trials = new List<DepartureChange>();
                var itinerary = ReadPlanRows(reference);
                var estimates = changes.Select(change => (Change: change,
                    Turnover: ReleasedTurnover(change, itinerary, input, purchases))).ToArray();
                var promising = estimates.Where(item => item.Turnover > 0 && item.Turnover > item.Change.QuotedLoss)
                    .OrderByDescending(item => item.Turnover - item.Change.QuotedLoss)
                    .ThenByDescending(item => item.Change.MovementSaved).FirstOrDefault();
                var closeQuote = changes.Where(change => change.Option.HasValue && change.QuotedLoss <= change.Allowance)
                    .OrderByDescending(change => change.MovementSaved).FirstOrDefault();
                if (promising.Change.GoodsId != null) trials.Add(promising.Change);
                if (closeQuote.GoodsId != null && closeQuote != promising.Change) trials.Add(closeQuote);
                if (trials.Count == 0)
                {
                    // A fixed small backstop catches a displaced sale or wait when the estimate is too conservative.
                    var backup = estimates.OrderByDescending(item => item.Turnover - item.Change.QuotedLoss)
                        .ThenByDescending(item => item.Change.MovementSaved).FirstOrDefault();
                    if (backup.Change.GoodsId != null) trials.Add(backup.Change);
                }
                var completed = new List<(CircuitState State, long Allowance)> { (reference, 0) };
                foreach (var trial in trials)
                {
                    var departure = new List<TradeRow>();
                    foreach (var row in rows)
                    {
                        if (!row.Purchase.HasValue || trial.GoodsId != row.GoodsId) departure.Add(row);
                        else if (trial.Option is { } option)
                            departure.Add(row with { Purchase = row.Purchase.Value with { ResaleStopIndex = option.Destination } });
                    }
                    var candidate = Search(departure: departure.ToArray());
                    if (candidate == null) continue;
                    long allowance = SameCarriedSales(reference.Last, candidate.Last) ? trial.Allowance : 0;
                    completed.Add((candidate, allowance));
                }
                var strongest = completed.OrderByDescending(item => item.State.RankedCash)
                    .ThenBy(item => item.State.SlotMovement).First().State;
                best = completed.Where(item => strongest.RankedCash - item.State.RankedCash <= item.Allowance)
                    .OrderBy(item => item.State.SlotMovement).ThenByDescending(item => item.State.RankedCash).First().State;
            }

            {
                // Validate high-value swaps before comparing completed plans. A lookup holds the same orders except for
                // their sale destinations. Every purchase, payment, stock use and cargo change is replayed.
                var rows = ReadPlanRows(best);
                var proposals = Reassignments(rows, input, cancellation);
                var revised = best;
                foreach (var proposal in proposals)
                {
                    var schedule = rows.ToArray();
                    Redirect(proposal.FirstRowIndex, proposal.FirstDestination);
                    if (proposal.SecondRowIndex >= 0) Redirect(proposal.SecondRowIndex, proposal.SecondDestination);
                    var trial = Search(fixedSchedule: schedule.ToLookup(row => row.StopIndex));
                    if (trial == null || !Outranks(trial, revised)) continue;
                    if (trial.SlotMovement > revised.SlotMovement && trial.RankedCash - revised.RankedCash <= proposal.Uncertainty)
                        continue;
                    revised = trial;

                    void Redirect(int rowIndex, int destination)
                    {
                        var existing = schedule[rowIndex];
                        schedule[rowIndex] = existing with { Purchase = existing.Purchase.Value with { ResaleStopIndex = destination } };
                    }
                }
                best = revised;
            }

            best = CompareSlotUse(best, input, purchases, schedule => Search(fixedSchedule: schedule), cancellation);
            best = CompareTargetedTrades(best, input, purchases, schedule => Search(fixedSchedule: schedule), cancellation);
            return best;
        }

        private static bool SameCarriedSales(PlanStep first, PlanStep second) =>
            Carried(first).SequenceEqual(Carried(second));

        private static IEnumerable<(int Stop, string Good, int Units)> Carried(PlanStep step)
        {
            for (; step != null; step = step.Previous)
                if (step.Row.RankedProceeds.HasValue && step.Row.PurchaseMarket == null)
                    yield return (step.Row.StopIndex, step.Row.GoodsId, step.Row.Units);
        }

        private static List<Reassignment> Reassignments(IReadOnlyList<TradeRow> rows, CircuitInput input, CancellationToken cancellation)
        {
            var route = input.Stops;
            var buys = Enumerable.Range(0, rows.Count).Where(i => rows[i].Purchase.HasValue).ToArray();
            var sales = rows.Where(row => row.RankedProceeds.HasValue).GroupBy(row => (row.MarketId, row.GoodsId))
                .ToDictionary(group => group.Key, group => group.Sum(row => row.Units));
            var proposals = new List<Reassignment>();
            foreach (int i in buys)
            {
                cancellation.ThrowIfCancellationRequested();
                var lot = rows[i];
                int old = lot.Purchase.Value.ResaleStopIndex;
                long oldProceeds = Proceeds(lot, old);
                for (int destination = lot.StopIndex + 1; destination < route.Count; destination++)
                {
                    if (destination == old || route[destination].MarketId == route[old].MarketId) continue;
                    if (sales.GetValueOrDefault((route[destination].MarketId, lot.GoodsId)) + lot.Units > MaxMarketStacks * lot.StackSize) continue;
                    long gain = Proceeds(lot, destination) - oldProceeds;
                    if (gain > 0) proposals.Add(new Reassignment(i, destination, -1, 0, gain, Saved(lot, old, destination),
                        Math.Max(Discount(lot, old, lot.Units), Discount(lot, destination, lot.Units))));
                }
            }
            foreach (var group in buys.GroupBy(i => rows[i].GoodsId))
                foreach (int i in group)
                    foreach (int j in group.Where(j => j > i))
                    {
                        var a = rows[i]; var b = rows[j];
                        int x = a.Purchase.Value.ResaleStopIndex, y = b.Purchase.Value.ResaleStopIndex;
                        if (x == y || route[x].MarketId == route[y].MarketId) continue;
                        if (sales.GetValueOrDefault((route[x].MarketId, a.GoodsId)) - a.Units + b.Units > MaxMarketStacks * a.StackSize ||
                            sales.GetValueOrDefault((route[y].MarketId, a.GoodsId)) - b.Units + a.Units > MaxMarketStacks * a.StackSize) continue;
                        long ax = Proceeds(a, y), bx = Proceeds(b, x);
                        if (ax <= 0 || bx <= 0) continue;
                        long gain = ax + bx - Proceeds(a, x) - Proceeds(b, y);
                        long saved = Saved(a, x, y) + Saved(b, y, x);
                        int net = Math.Abs(a.Units - b.Units);
                        long uncertainty = Math.Max(Discount(a, x, net), Discount(b, y, net));
                        if (gain > 0 || (gain == 0 && saved > 0)) proposals.Add(new Reassignment(i, y, j, x, gain, saved, uncertainty));
                    }
            var flexible = new List<Reassignment>();
            foreach (var group in buys.GroupBy(i => rows[i].GoodsId))
                foreach (int i in group)
                    foreach (int j in group.Where(j => j > i))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var a = rows[i]; var b = rows[j];
                        int x = a.Purchase.Value.ResaleStopIndex, y = b.Purchase.Value.ResaleStopIndex;
                        if (a.Units == b.Units) continue;
                        var aOptions = Enumerable.Range(a.StopIndex + 1, route.Count - a.StopIndex - 1)
                            .Where(n => n != x && Proceeds(a, n) > 0).OrderByDescending(n => Proceeds(a, n)).Take(4);
                        var bOptions = Enumerable.Range(b.StopIndex + 1, route.Count - b.StopIndex - 1)
                            .Where(n => n != y && Proceeds(b, n) > 0).OrderByDescending(n => Proceeds(b, n)).Take(4).ToArray();
                        foreach (int aa in aOptions)
                            foreach (int bb in bOptions)
                            {
                                if (aa == y && bb == x) continue;
                                string aMarket = route[aa].MarketId, bMarket = route[bb].MarketId;
                                if (aMarket == bMarket) continue;
                                if (!Fits(aMarket, a.Units) || !Fits(bMarket, b.Units)) continue;
                                long gain = Proceeds(a, aa) + Proceeds(b, bb) - Proceeds(a, x) - Proceeds(b, y);
                                long saved = Saved(a, x, aa) + Saved(b, y, bb);
                                if (gain > 0 || (gain == 0 && saved > 0)) flexible.Add(new Reassignment(i, aa, j, bb, gain, saved,
                                    Math.Max(Math.Max(Discount(a, x, a.Units), Discount(a, aa, a.Units)),
                                        Math.Max(Discount(b, y, b.Units), Discount(b, bb, b.Units)))));
                            }
                        bool Fits(string market, int added)
                        {
                            int reserved = sales.GetValueOrDefault((market, a.GoodsId));
                            if (route[x].MarketId == market) reserved -= a.Units;
                            if (route[y].MarketId == market) reserved -= b.Units;
                            return reserved + added <= MaxMarketStacks * a.StackSize;
                        }
                    }
            return proposals.Where(p => p.SecondRowIndex >= 0).OrderByDescending(p => p.ExpectedGain).ThenByDescending(p => p.SavedMovement).Take(3)
                .Concat(flexible.OrderByDescending(p => p.ExpectedGain).ThenByDescending(p => p.SavedMovement).Take(1))
                .Concat(proposals.Where(p => p.SecondRowIndex < 0).OrderByDescending(p => p.ExpectedGain).ThenByDescending(p => p.SavedMovement).Take(2))
                .ToList();

            long Proceeds(TradeRow lot, int destination)
            {
                if (destination <= lot.StopIndex || route[destination].MarketId == lot.MarketId || route[destination].Days == null ||
                    !SalePrices(route[destination]).TryGetValue(lot.GoodsId, out var quote)) return 0;
                return (long)(RankSalePrice(quote, route[destination], input.MarketStockLifetime) * lot.Units);
            }
            long Discount(TradeRow lot, int destination, int units)
            {
                if (!SalePrices(route[destination]).TryGetValue(lot.GoodsId, out var quote)) return 0;
                return (long)quote.PerUnit * units - (long)(RankSalePrice(quote, route[destination], input.MarketStockLifetime) * units);
            }
            long Saved(TradeRow lot, int old, int proposed) => Stacks(lot.Units, lot.StackSize) *
                (MovementBetween(route, lot.StopIndex, old) - MovementBetween(route, lot.StopIndex, proposed));
        }

        private static long ReleasedTurnover(DepartureChange change, List<TradeRow> plan, CircuitInput input, ResaleOption[][][] purchases)
        {
            var lot = plan.First(row => row.StopIndex == 0 && row.GoodsId == change.GoodsId && row.Purchase.HasValue);
            int start = change.Option?.Destination ?? 1;
            int end = lot.Purchase.Value.ResaleStopIndex;
            if (start >= end) return 0;
            var bought = new Dictionary<(string Market, string Good), int>();
            var sold = new Dictionary<(string Market, string Good), int>();
            int[] free = new int[input.Stops.Count];
            long[] cash = new long[input.Stops.Count];
            int slots = input.FreeSlots;
            long remainingCash = input.Cash;
            var visits = plan.ToLookup(row => row.StopIndex);
            for (int i = 0; i < free.Length; i++)
            {
                foreach (var row in visits[i])
                {
                    var key = (row.MarketId, row.GoodsId);
                    if (row.Purchase.HasValue) bought[key] = bought.GetValueOrDefault(key) + row.Units;
                    if (row.RankedProceeds.HasValue) sold[key] = sold.GetValueOrDefault(key) + row.Units;
                    slots = row.FreeMainSlots ?? slots;
                    remainingCash = row.TotalCash;
                }
                free[i] = slots;
                cash[i] = remainingCash;
            }
            var originalSale = (input.Stops[end].MarketId, change.GoodsId);
            sold[originalSale] = sold.GetValueOrDefault(originalSale) - lot.Units;
            if (change.Option is { } early)
            {
                var earlySale = (input.Stops[early.Destination].MarketId, change.GoodsId);
                sold[earlySale] = sold.GetValueOrDefault(earlySale) + lot.Units;
            }
            else
            {
                var originalBuy = (input.Stops[0].MarketId, change.GoodsId);
                bought[originalBuy] = bought.GetValueOrDefault(originalBuy) - lot.Units;
            }
            var best = new long[free.Length];
            for (int origin = end - 1; origin >= start; origin--)
            {
                best[origin] = best[origin + 1];
                foreach (var group in purchases[origin])
                    foreach (var option in group)
                    {
                        var product = option.Product;
                        if (option.Destination > end) continue;
                        // Credit a released slot only if the existing plan is out of room on an affected leg.
                        if (!Enumerable.Range(origin, option.Destination - origin).Any(leg => free[leg] <= 0)) continue;
                        int available = product.ComparisonQuantity - bought.GetValueOrDefault((input.Stops[origin].MarketId, product.Id));
                        int room = product.StackSize * MaxMarketStacks - sold.GetValueOrDefault((input.Stops[option.Destination].MarketId, product.Id));
                        int units = product.AffordableQuantity(Math.Min(product.StackSize, Math.Min(available, room)), cash[origin]);
                        if (units <= 0) continue;
                        long margin = option.RankedMargin(units);
                        if (margin > 0) best[origin] = Math.Max(best[origin], margin + best[option.Destination]);
                    }
            }
            return best[start];
        }

        private static CircuitState SearchCircuit(CircuitInput input, CircuitState start, long mainSlots, bool provisionsCovered,
            ILookup<int, TradeRow> fixedRows, IReadOnlyList<TradeRow> mandatory, string[] originalGoods,
            Dictionary<string, SaleOutlet[]>[] bestRemainingSale, ResaleOption[][][] purchases,
            List<PurchaseProbe> probes, bool deferLocalBuys, ResaleOption? earlierResale, CancellationToken cancellation,
            TradeRow[] departure, ILookup<int, TradeRow> fixedSchedule, int firstStop)
        {
            var stops = input.Stops;
            var states = new List<CircuitState> { start };
            var earlierOptions = earlierResale is { } resale ? new[] { resale } : null;

            for (int stopIndex = firstStop; stopIndex < stops.Count; stopIndex++)
            {
                cancellation.ThrowIfCancellationRequested();
                var stop = stops[stopIndex];
                var pinned = fixedSchedule?[stopIndex].ToArray() ?? (stopIndex == 0 ? departure : null);
                foreach (var state in states)
                {
                    foreach (var row in fixedRows[stopIndex]) ApplyMandatory(state, row);
                    DeliverShipments(state, stop, stopIndex, input.Day);
                }

                var remainingPrices = bestRemainingSale[stopIndex];
                var buyingStops = Enumerable.Range(stopIndex + 1, stops.Count - stopIndex - 1)
                    .Where(index => purchases[index].Length > 0).Take(3).ToArray();
                var laterProbes = probes.Where(probe => probe.Origin > stopIndex).ToArray();
                var laterMandatory = mandatory.Where(row => row.StopIndex > stopIndex).ToArray();
                bool compareDeparture = stopIndex == 0 && pinned == null;
                foreach (string good in originalGoods)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!SalePrices(stop).TryGetValue(good, out var quote) || quote.PerUnit <= 0) continue;
                    decimal rankedUnitPrice = RankSalePrice(quote, stop, input.MarketStockLifetime);
                    var candidates = new List<CircuitState>();
                    int? fixedSale = pinned?.Where(row => row.GoodsId == good && row.RankedProceeds.HasValue &&
        row.PurchaseMarket == null && !row.SupplyPrerequisite).Sum(row => row.Units);
                    if (fixedSale == 0) continue;
                    foreach (var state in states)
                        candidates.AddRange(SaleChoices(state, stop, stopIndex, good, quote, rankedUnitPrice)
                            .Where(choice => fixedSale == null || (choice != state && choice.Last.Row.Units == fixedSale)));
                    if (candidates.Count == 0) return null;
                    states = compareDeparture ? KeepLocalBaskets(candidates, remainingPrices) :
                        KeepBest(candidates, remainingPrices, buyingStops, laterProbes, laterMandatory);
                }

                if (stopIndex == 0 && provisionsCovered)
                {
                    foreach (var offer in input.Offers.OrderByDescending(offer => offer.Reward)
                        .ThenBy(offer => offer.FactionId, StringComparer.Ordinal).Take(PurchaseGoodsPerStop))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        int destination = FindStop(stops, offer.Destination, 1);
                        if (destination < 0) continue;
                        var candidates = new List<CircuitState>();
                        if (pinned != null && !pinned.Any(row => row.Accept is { } acceptance && acceptance.Instance == offer.Instance && acceptance.FactionId == offer.FactionId)) continue;
                        foreach (var state in states)
                            candidates.AddRange(MissionChoices(state, stop, offer, destination).Where(choice => pinned == null || choice != state));
                        if (candidates.Count == 0) return null;
                        states = compareDeparture ? KeepLocalBaskets(candidates, remainingPrices) :
                        KeepBest(candidates, remainingPrices, buyingStops, laterProbes, laterMandatory);
                    }
                }

                if (!deferLocalBuys || stopIndex > 0)
                {
                    foreach (var options in purchases[stopIndex])
                    {
                        cancellation.ThrowIfCancellationRequested();
                        bool required = stopIndex == 0 && earlierOptions != null && options[0].Product.Id == earlierOptions[0].Product.Id;
                        var destinations = required ? earlierOptions : options;
                        int? fixedUnits = null;
                        if (pinned != null)
                        {
                            var planned = pinned.FirstOrDefault(row => row.GoodsId == options[0].Product.Id && row.Purchase.HasValue);
                            if (planned.Purchase is not { } fixedBuy) continue;
                            destinations = options.Where(option => option.Destination == fixedBuy.ResaleStopIndex).ToArray();
                            if (destinations.Length == 0)
                            {
                                var target = stops[fixedBuy.ResaleStopIndex];
                                if (fixedSchedule == null || !SalePrices(target).TryGetValue(planned.GoodsId, out var quote)) return null;
                                destinations = new[]{options[0] with {Destination=fixedBuy.ResaleStopIndex,Quote=quote,
                                    RankedUnitPrice=RankSalePrice(quote,target,input.MarketStockLifetime)}};
                            }
                            required = true;
                            fixedUnits = planned.Units;
                        }
                        var candidates = new List<CircuitState>();
                        foreach (var state in states)
                            candidates.AddRange(PurchaseChoices(state, stops, stopIndex, destinations, required, fixedUnits));
                        if (candidates.Count == 0) return null;
                        states = compareDeparture ? KeepLocalBaskets(candidates, remainingPrices) :
                        KeepBest(candidates, remainingPrices, buyingStops, laterProbes, laterMandatory);
                    }
                }

                if (compareDeparture)
                    states = KeepCompletedDepartures(states, remainingPrices, buyingStops, laterProbes, laterMandatory);
                if (stopIndex + 1 == stops.Count) continue;
                long distance = MovementBetween(stops, stopIndex, stopIndex + 1);
                foreach (var state in states)
                    state.SlotMovement += Math.Max(0, mainSlots - state.FreeSlots) * distance;
            }

            return states.OrderByDescending(state => state.RankedCash)
                .ThenBy(state => state.SlotMovement).First();
        }

        /**
            <summary>Retains a bounded set of distinct continuation candidates according to their projected outcomes.</summary>
        */
        private static List<CircuitState> KeepBest(List<CircuitState> candidates, Dictionary<string, SaleOutlet[]> remainingPrices,
            IReadOnlyList<int> buyingStops, IReadOnlyList<PurchaseProbe> probes, IReadOnlyList<TradeRow> mandatory)
        {
            if (candidates.Count <= CircuitWidth) return candidates;
            var ranked = candidates.Select(state => (State: state, Value: PotentialCash(state, remainingPrices)))
                .OrderByDescending(candidate => candidate.Value).ThenBy(candidate => candidate.State.SlotMovement).ToList();
            int rotationCount = probes.Count > 0 ? RotationAlternatives : 0;
            int capacityAlternatives = buyingStops.Count > 0 ? 4 : 0;
            int preferredCount = CircuitWidth - 2 - buyingStops.Count - rotationCount - capacityAlternatives;
            var best = ranked.Take(preferredCount).Select(candidate => candidate.State).ToList();
            // Keep alternatives that free space before a later purchase, including lots sold on arrival.
            foreach (var spare in new[] { ranked.OrderByDescending(item => item.State.FreeSlots).First().State,
                         ranked.OrderByDescending(item => item.State.Cash).First().State })
                if (!best.Contains(spare)) best.Add(spare);
            var arrivingGoods = new Dictionary<string, int>();
            foreach (int stop in buyingStops)
            {
                var spare = ranked.OrderByDescending(item => SpaceAtPurchase(item.State, stop, mandatory, arrivingGoods, out _)).First().State;
                if (!best.Contains(spare)) best.Add(spare);
            }
            if (capacityAlternatives > 0)
            {
                // Reserve room for distinct near-term cargo trajectories within the existing width.
                var occupiedProfiles = best.Select(CapacityProfile).ToHashSet();
                foreach (var (candidate, _) in ranked.Take(CircuitWidth * 2))
                {
                    if (!occupiedProfiles.Add(CapacityProfile(candidate))) continue;
                    best.Add(candidate);
                    if (--capacityAlternatives == 0) break;
                }
            }

            (int Current, int First, int Second) CapacityProfile(CircuitState state) =>
                (state.FreeSlots, SpaceAtPurchase(state, buyingStops[0], mandatory, arrivingGoods, out _),
                    buyingStops.Count > 1 ? SpaceAtPurchase(state, buyingStops[1], mandatory, arrivingGoods, out _) : -1);
            if (rotationCount > 0)
            {
                // Compare the largest missed opportunity. Adding the margins would count trades that might share cargo space.
                var missedMargin = new long[ranked.Count];
                var margin = new long[ranked.Count];
                {
                    {
                        foreach (var group in probes.GroupBy(p => p.Origin))
                        {
                            var probe = group.First();
                            long attainableMargin = 0;
                            for (int i = 0; i < ranked.Count; i++)
                            {
                                margin[i] = FuturePurchaseMargin(ranked[i].State, probe, mandatory, arrivingGoods);
                                attainableMargin = Math.Max(attainableMargin, margin[i]);
                            }
                            for (int i = 0; i < ranked.Count; i++)
                                missedMargin[i] = Math.Max(missedMargin[i], attainableMargin - margin[i]);
                        }
                        int keep = rotationCount / 2;
                        foreach (int i in Enumerable.Range(0, ranked.Count).OrderByDescending(i => ranked[i].Value - missedMargin[i]))
                        {
                            if (best.Contains(ranked[i].State)) continue;
                            best.Add(ranked[i].State);
                            rotationCount--;
                            if (--keep == 0) break;
                        }
                    }
                    int firstOrigin = probes[0].Origin;
                    var origins = probes.Where(probe => probe.Origin < firstOrigin + 6)
                        .GroupBy(probe => probe.Origin).OrderByDescending(group => group.Key)
                        .Select(group => group.ToArray()).ToArray();
                    for (int i = 0; i < ranked.Count; i++)
                        margin[i] = BestChain(ranked[i].State, origins, mandatory, arrivingGoods);
                    long attainable = margin.Max();
                    for (int i = 0; i < ranked.Count; i++)
                        missedMargin[i] = attainable - margin[i];
                }
                var keys = probes.GroupBy(probe => probe.Origin).Select(group => group.First()).Take(8).ToArray();
                var profiles = best.Select(Profile).ToHashSet();
                var rotationOrder = Enumerable.Range(0, ranked.Count).OrderByDescending(i => ranked[i].Value - missedMargin[i]);
                foreach (int i in rotationOrder)
                {
                    if (rotationCount == 0) break;
                    if (!profiles.Add(Profile(ranked[i].State))) continue;
                    if (best.Contains(ranked[i].State)) continue;
                    best.Add(ranked[i].State);
                    if (--rotationCount == 0) break;
                }
                string Profile(CircuitState state) => string.Join(";", keys.Select(probe =>
                    $"{state.Bought.GetValueOrDefault((probe.Market, probe.Option.Product.Id))},{state.Sold.GetValueOrDefault((probe.Destination, probe.Option.Product.Id))}"));
            }
            foreach (var (state, _) in ranked.Skip(preferredCount))
            {
                if (best.Count >= CircuitWidth) break;
                if (!best.Contains(state)) best.Add(state);
            }
            return best;
        }

        private static long BestChain(CircuitState state, PurchaseProbe[][] origins,
            IReadOnlyList<TradeRow> mandatory, Dictionary<string, int> arrivingGoods)
        {
            int first = origins[^1][0].Origin;
            int last = origins[0][0].Origin;
            Span<long> gains = stackalloc long[last - first + 2];
            gains.Clear();
            var paths = new ChainLegNode[gains.Length];
            int nextOrigin = last + 1;
            foreach (var group in origins)
            {
                int origin = group[0].Origin;
                int at = origin - first;
                for (int skip = nextOrigin - first - 1; skip > at; skip--)
                {
                    gains[skip] = gains[skip + 1];
                    paths[skip] = paths[skip + 1];
                }
                gains[at] = gains[at + 1];
                paths[at] = paths[at + 1];
                int slots = SpaceAtPurchase(state, origin, mandatory, arrivingGoods, out long cash);
                ChainLeg? winner = null;
                foreach (var probe in group)
                {
                    var product = probe.Option.Product;
                    int tail = Math.Min(probe.Option.Destination - first, gains.Length - 1);
                    int purchaseRoom = product.ComparisonQuantity - state.Bought.GetValueOrDefault((probe.Market, product.Id));
                    int saleRoom = MaxMarketStacks * product.StackSize -
                        state.Sold.GetValueOrDefault((probe.Destination, product.Id));
                    for (var leg = paths[tail]; leg != null; leg = leg.Leg.Tail)
                    {
                        if (leg.Leg.Probe.Option.Product.Id != product.Id) continue;
                        if (leg.Leg.Probe.Market == probe.Market) purchaseRoom -= leg.Leg.Units;
                        if (leg.Leg.Probe.Destination == probe.Destination) saleRoom -= leg.Leg.Units;
                    }
                    state.Cargo.TryGetValue(product.Id, out var balance);
                    int remaining = Math.Max(0, balance.MainUnits - arrivingGoods.GetValueOrDefault(product.Id));
                    int occupied = remaining < balance.MainUnits ? Math.Min(balance.Slots, Stacks(remaining, balance.Stack)) : balance.Slots;
                    int space = (occupied + Math.Min(1, slots)) * product.StackSize - remaining;
                    int limit = Math.Min(Math.Min(space, product.StackSize), Math.Min(purchaseRoom, saleRoom));
                    int units = product.AffordableQuantity(limit, cash);
                    if (units <= 0) continue;
                    long margin = probe.Option.RankedMargin(units);
                    if (margin <= 0 || margin + gains[tail] <= gains[at]) continue;
                    gains[at] = margin + gains[tail];
                    winner = new ChainLeg(probe, units, paths[tail]);
                }
                if (winner is { } legWinner) paths[at] = new ChainLegNode(legWinner);
                nextOrigin = origin;
            }
            return gains[0];
        }

        /**
            <summary>Builds candidate resale destinations for products available at an origin stop.</summary>
        */
        private static IEnumerable<ResaleOption[]> PurchaseOptions(IReadOnlyList<Stop> stops, int origin,
            int marketStockLifetime, CancellationToken cancellation)
        {
            var stock = stops[origin].Stock;
            if (stock == null || origin + 1 == stops.Count) yield break;
            if (stops[origin].Days is not int arrival) yield break;
            var groups = new List<ResaleOption[]>();
            foreach (var observed in stock.Values)
            {
                cancellation.ThrowIfCancellationRequested();
                bool forecast = stops[origin].LivePrices == null && (long)observed.Age + arrival >= marketStockLifetime;
                var product = forecast ? observed with { Stock = observed.ReplenishmentFloor } : observed;
                if (product.Supplies || product.Stock <= 0 || product.StackSize <= 0 || product.BuyPrice <= 0) continue;
                var options = new List<ResaleOption>();
                for (int i = origin + 1; i < stops.Count; i++)
                {
                    var destination = stops[i];
                    if (destination.Days == null || destination.MarketId == stops[origin].MarketId ||
                        !SalePrices(destination).TryGetValue(product.Id, out var quote) || quote.PerUnit <= 0) continue;
                    decimal rankedUnitPrice = RankSalePrice(quote, destination, marketStockLifetime);
                    if (rankedUnitPrice <= Math.Min(product.BuyPrice, product.UnitBuyPrice(1))) continue;
                    // Keep later occurrences as alternatives when another order uses the earlier market's allowance.
                    options.Add(new ResaleOption(product, i, quote, forecast, rankedUnitPrice));
                }
                if (options.Count == 0) continue;
                var selected = options.Take(2).Concat(options.OrderByDescending(option => option.RankedMargin(option.Product.StackSize))
                    .ThenBy(option => option.Destination)).Distinct().Take(ResaleOptionsPerGood).ToArray();
                groups.Add(selected);
            }
            foreach (var group in groups.OrderByDescending(items => items.Max(item =>
                         item.RankedMargin(item.Product.UnitsForOneSlot)))
                     .ThenBy(items => items[0].Product.Id, StringComparer.Ordinal).Take(PurchaseGoodsPerStop))
            {
                yield return group;
            }
        }

        private static IEnumerable<CircuitState> PurchaseChoices(CircuitState state, IReadOnlyList<Stop> stops, int index,
            IReadOnlyList<ResaleOption> options, bool required, int? fixedUnits = null)
        {
            if (!required) yield return state;
            var product = options[0].Product;
            var market = stops[index].MarketId;
            var buyKey = (market, product.Id);
            int used = state.Bought.GetValueOrDefault(buyKey);
            state.Cargo.TryGetValue(product.Id, out var balance);
            long capacity = ((long)balance.Slots + state.FreeSlots) * product.StackSize - balance.MainUnits;
            int maximum = product.AffordableQuantity((int)Math.Min(product.ComparisonQuantity - (long)used, capacity), state.Cash);
            foreach (var option in options)
            {
                var saleKey = (stops[option.Destination].MarketId, product.Id);
                int reserved = state.Sold.GetValueOrDefault(saleKey);
                int unitsAtDestination = (int)Math.Min(maximum, MaxMarketStacks * (long)product.StackSize - reserved);
                var quantities = fixedUnits.HasValue
                    ? (fixedUnits.Value <= unitsAtDestination ? new[] { fixedUnits.Value } : Array.Empty<int>())
                    : LotSizes(unitsAtDestination, product.StackSize);
                foreach (int units in quantities)
                {
                    long cost = product.PurchaseCost(units);
                    if (cost <= 0 || cost > state.Cash || cost > int.MaxValue || (long)option.Quote.PerUnit * units > int.MaxValue ||
                        option.RankedMargin(units) <= 0) continue;
                    var buy = state.Copy();
                    buy.Bought[buyKey] = used + units;
                    buy.Sold[saleKey] = reserved + units;
                    int before = buy.ChangeCargo(product.Id, units, product.StackSize);
                    buy.Shipments.Add(new Shipment(option.Destination, option, units, null, market));
                    int? carryDays = stops[option.Destination].Days - stops[index].Days;
                    buy.AddRow(new TradeRow(product.Id, market, index, units, product.StackSize, before, product.UnitBuyPrice(units),
                        product.Age, 0, -(int)cost, null, Purchase: new TradePurchase(product, saleKey.MarketId,
                            option.Margin(units), false, option.ForecastStock, carryDays, option.RankedMargin(units), option.Destination)));
                    yield return buy;
                }
            }
        }
    }
}
