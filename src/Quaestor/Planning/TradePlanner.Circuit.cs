using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private const int CircuitWidth = 32;
    private const int PurchaseGoodsPerStop = 32;
    private const int ResaleOptionsPerGood = 5;
    private const int MaxMarketStacks = 2;
    private const int RotationAlternatives = 8;

    internal readonly record struct PurchaseReceipt(decimal UnitCost, int Remaining);

    /**
        <summary>Managed snapshot of the itinerary, cargo, treasury, contracts and supply budget at the start of a calculation.</summary>
    */
    internal sealed class CircuitInput
    {
        internal CircuitInput(IReadOnlyList<CargoLot> cargo, IReadOnlyList<Stop> stops, int freeSlots, int cash,
            IReadOnlyList<Contract> contracts, IReadOnlyList<MissionOffer> offers, int day, ProvisionBudget provisions,
            int marketStockLifetime, IReadOnlyDictionary<string, PurchaseReceipt> departurePurchases = null,
            IReadOnlyDictionary<string, decimal> departureSalePrices = null)
        {
            Cargo = cargo;
            Stops = stops;
            FreeSlots = freeSlots;
            Cash = cash;
            Contracts = contracts;
            Offers = offers;
            Day = day;
            Provisions = provisions;
            MarketStockLifetime = marketStockLifetime;
            DeparturePurchases = departurePurchases ?? new Dictionary<string, PurchaseReceipt>();
            DepartureSalePrices = departureSalePrices ?? new Dictionary<string, decimal>();
        }

        internal IReadOnlyList<CargoLot> Cargo { get; }
        internal IReadOnlyList<Stop> Stops { get; }
        internal int FreeSlots { get; }
        internal int Cash { get; }
        internal IReadOnlyList<Contract> Contracts { get; }
        internal IReadOnlyList<MissionOffer> Offers { get; }
        internal int Day { get; }
        internal ProvisionBudget Provisions { get; }
        internal int MarketStockLifetime { get; }
        internal IReadOnlyDictionary<string, PurchaseReceipt> DeparturePurchases { get; }
        internal IReadOnlyDictionary<string, decimal> DepartureSalePrices { get; }
    }

    private readonly record struct CargoBalance(int Units, int MainUnits, int Slots, int Stack);
    private readonly record struct SaleOutlet(string Market, decimal UnitPrice);
    private readonly record struct ResaleOption(MarketBrowse.Product Product, int Destination, Price Quote, bool ForecastStock,
        decimal RankedUnitPrice)
    {
        internal long Margin(int units) => (long)Quote.PerUnit * units - Product.PurchaseCost(units);

        internal long RankedProceeds(int units) => (long)(RankedUnitPrice * units);
        internal long RankedMargin(int units) => RankedProceeds(units) - Product.PurchaseCost(units);
        internal long QuoteDiscount(int units) => (long)Quote.PerUnit * units - RankedProceeds(units);
    }
    private readonly record struct EarlierResale(ResaleOption Option, int Units, long QuoteAllowance, long SlotMovementSaved);
    private readonly record struct PurchaseProbe(int Origin, string Market, string Destination, ResaleOption Option);
    private readonly record struct Shipment(int Destination, ResaleOption? Resale, int Units, MissionOffer? Mission,
        string PurchaseMarket = null);
    /**
        <summary>One projected operation and a link to the previous operation, shared by candidate continuations.</summary>
    */
    private sealed class PlanStep
    {
        internal PlanStep(TradeRow row, PlanStep previous)
        {
            Row = row;
            Previous = previous;
        }

        internal TradeRow Row { get; }
        internal PlanStep Previous { get; }
    }

    /**
        <summary>Projected ledger for one candidate continuation, including cargo, cash, market reservations and committed shipments.</summary>
    */
    private sealed class CircuitState
    {
        internal int FreeSlots;
        internal long Cash;
        internal long ResaleConfidenceAdjustment;
        internal long RankedCash => Cash - ResaleConfidenceAdjustment;
        internal long SlotMovement;
        internal PlanStep Last;
        internal List<Shipment> Shipments = new();
        internal Dictionary<string, CargoBalance> Cargo = new();
        internal Dictionary<string, int> Saleable = new();
        internal Dictionary<(string Market, string Good), int> Bought = new();
        internal Dictionary<(string Market, string Good), int> Sold = new();
        internal IReadOnlyDictionary<string, PurchaseReceipt> DeparturePurchases;
        internal IReadOnlyDictionary<string, decimal> DepartureSalePrices;

        internal CircuitState Copy() => new()
        {
            FreeSlots = FreeSlots,
            Cash = Cash,
            ResaleConfidenceAdjustment = ResaleConfidenceAdjustment,
            SlotMovement = SlotMovement,
            Last = Last,
            Shipments = new(Shipments),
            Cargo = new(Cargo),
            Saleable = new(Saleable),
            Bought = new(Bought),
            Sold = new(Sold),
            DeparturePurchases = DeparturePurchases,
            DepartureSalePrices = DepartureSalePrices
        };

        internal void AddRow(TradeRow row)
        {
            Cash += row.Total;
            Last = new PlanStep(row with { TotalCash = Cash, FreeMainSlots = FreeSlots }, Last);
        }

        /**
            <summary>Updates occupied whole-stack slots alongside the managed goods balance and returns the previous unit count.</summary>
        */
        internal int ChangeCargo(string good, int units, int stack)
        {
            Cargo.TryGetValue(good, out var before);
            int main = Math.Max(0, before.MainUnits + units);
            int slots = stack <= 0 ? before.Slots : units < 0
                ? Math.Min(before.Slots, Stacks(main, stack))
                : Math.Max(before.Slots, Stacks(main, stack));
            FreeSlots += before.Slots - slots;
            Cargo[good] = new CargoBalance(before.Units + units, main, slots, stack);
            return before.Units;
        }
    }

    internal readonly record struct CircuitTiming(double PrimarySearchMs, double SlotReuseSearchMs, double ReplayMs, bool SelectedSlotReuse,
        long Gain, long SavedSlotMovement, Exception AlternativeError, double WaitingMs = 0, bool SelectedWaiting = false,
        double ReviewMs = 0, bool SelectedReview = false, bool SelectedCargoReuse = false);

    /**
        <summary>Plans one itinerary from a managed snapshot, including departure supplies and contract reservations.</summary>
    */
    public static List<TradeRow> PlanCircuit(CircuitInput input, CancellationToken cancellation) =>
        PlanCircuit(input, cancellation, out _);

    /**
        <summary>Compares complete plans from the primary and slot-reuse searches, then validates and improves the selected continuation.</summary>
    */
    internal static List<TradeRow> PlanCircuit(CircuitInput input, CancellationToken cancellation, out CircuitTiming timing)
        => PlanCircuit(input, cancellation, out timing, reviewDeparture: true);

    private static List<TradeRow> PlanCircuit(CircuitInput input, CancellationToken cancellation, out CircuitTiming timing,
        bool reviewDeparture)
    {
        var clock = Stopwatch.StartNew();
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
        }
        CircuitState Search(bool deferLocalBuys = false, ResaleOption? earlierResale = null, CircuitState prefix = null,
            int firstStop = 0) => SearchCircuit(input, prefix ?? start.Copy(), mainSlots, provisionsCovered, fixedRows,
                mandatory, originalGoods, bestRemainingSale, purchases, probes, deferLocalBuys, earlierResale, firstStop,
                cancellation);

        CircuitState ReplayPrefix(int throughStop, ILookup<int, TradeRow> schedule, bool exactSales = false)
        {
            var replay = start.Copy();
            for (int index = 0; index <= throughStop; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                replay = ReplayStop(input, replay, index, schedule[index], fixedRows[index], purchases[index], mainSlots, exactSales);
                if (replay == null) return null;
            }
            return replay;
        }

        var best = Search();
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

        if (hasLocalPurchase && HasLocalPurchase(best.Last))
            best = ImproveDeparture(best, input, purchases, rows =>
            {
                var departure = ReplayStop(input, start.Copy(), 0, rows, fixedRows[0], purchases[0], mainSlots);
                return departure == null ? null : Search(prefix: departure, firstStop: 1);
            }, cancellation);

        best = ImproveResaleAssignments(best, input, schedule => ReplayPrefix(stops.Count - 1, schedule), cancellation);
        best = ImproveMidroute(best, input, purchases, (throughStop, schedule) =>
        {
            var prefix = ReplayPrefix(throughStop, schedule);
            return prefix == null ? null : Search(prefix: prefix, firstStop: throughStop + 1);
        }, cancellation);
        if (!HasLocalPurchase(best.Last) && purchases[0].Length > 0)
            best = RecoverDeparturePurchase(best, input, purchases[0], (stop, schedule) => ReplayPrefix(stop, schedule),
                (stop, prefix) => Search(prefix: prefix, firstStop: stop + 1), cancellation);
        CircuitState ReplayFull(ILookup<int, TradeRow> schedule) => ReplayPrefix(stops.Count - 1, schedule);
        var departure = CompareDepartureProducts(best, input, purchases[0], ReplayFull, cancellation);
        departure = CompareDepartureTurnover(departure, input, purchases, ReplayFull, cancellation);
        departure = CompareMultiSlotTurnover(departure, input, purchases, ReplayFull, cancellation);
        double primarySearchMs = clock.Elapsed.TotalMilliseconds;
        if (stops.Count < 2)
        {
            timing = new CircuitTiming(primarySearchMs, 0, 0, false, 0, 0, null);
            return departure;
        }

        // SlotReuseSearch proposes a complete plan. Run its orders through the incumbent ledger before publishing any rows.
        cancellation.ThrowIfCancellationRequested();
        clock.Restart();
        double slotReuseSearchMs = 0;
        double replayMs = 0;
        bool selectedSlotReuse = false;
        var incumbent = departure;
        Exception alternativeError = null;
        long adjustedCash = EndingRankedCash(departure, input.Cash);
        long occupied = OccupiedSlotMovement(departure, input, mainSlots);
        try
        {
            var candidate = SlotReuseSearch.PlanCircuit(input, cancellation);
            slotReuseSearchMs = clock.Elapsed.TotalMilliseconds;
            cancellation.ThrowIfCancellationRequested();
            if (candidate.RankedCash > adjustedCash ||
                (candidate.RankedCash == adjustedCash && candidate.SlotMovement < occupied))
            {
                clock.Restart();
                var replay = ReplayFull(ReadPlanRows(candidate).Where(IsScheduledOrder).ToLookup(row => row.StopIndex));
                replayMs = clock.Elapsed.TotalMilliseconds;
                if (replay != null && replay.Cash == candidate.Cash && replay.RankedCash == candidate.RankedCash &&
                    replay.SlotMovement == candidate.SlotMovement)
                {
                    selectedSlotReuse = true;
                    incumbent = ReadPlanRows(replay);
                }
            }
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            alternativeError = error;
            if (slotReuseSearchMs == 0) slotReuseSearchMs = clock.Elapsed.TotalMilliseconds;
            else replayMs = clock.Elapsed.TotalMilliseconds;
        }
        clock.Restart();
        CircuitState waiting = null;
        CircuitState SearchContinuation(CircuitState prefix, int firstStop) =>
            Search(prefix: prefix.Copy(), firstStop: firstStop);
        try
        {
            waiting = CompareGroupedWaiting(incumbent, input, mainSlots, (stop, schedule) => ReplayPrefix(stop, schedule), SearchContinuation, cancellation);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            alternativeError ??= error;
        }
        double waitingMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        if (waiting != null) incumbent = ReadPlanRows(waiting);
        CircuitState reviewed = null;
        try
        {
            reviewed = ReviewWinningPlan(incumbent, waiting, input, mainSlots, (stop, schedule) => ReplayPrefix(stop, schedule), SearchContinuation,
                cancellation);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            alternativeError ??= error;
        }
        if (reviewed != null) incumbent = ReadPlanRows(reviewed);
        CircuitState reused = null;
        try
        {
            reused = CompareCarriedCargoReuse(incumbent, reviewed ?? waiting, input, mainSlots, (stop, schedule) => ReplayPrefix(stop, schedule), cancellation);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            alternativeError ??= error;
        }
        if (reused != null) incumbent = ReadPlanRows(reused);
        incumbent = ConsolidateSameVisitTrades(incumbent, input, mainSlots,
            schedule => ReplayPrefix(stops.Count - 1, schedule, exactSales: true), cancellation);
        if (reviewDeparture)
        {
            try
            {
                incumbent = ReviewDeparturePurchase(incumbent, input, mainSlots,
                    (stop, schedule) => ReplayPrefix(stop, schedule, exactSales: true), SearchContinuation, cancellation);
                incumbent = FillDepartureSlot(incumbent, input, purchases[0],
                    schedule => ReplayPrefix(stops.Count - 1, schedule, exactSales: true), cancellation);
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException)
            {
                alternativeError ??= error;
            }
        }
        timing = new CircuitTiming(primarySearchMs, slotReuseSearchMs, replayMs, selectedSlotReuse,
            EndingRankedCash(incumbent, input.Cash) - adjustedCash,
            occupied - OccupiedSlotMovement(incumbent, input, mainSlots),
            alternativeError, waitingMs, waiting != null, clock.Elapsed.TotalMilliseconds, reviewed != null, reused != null);
        return incumbent;
    }

    /**
        <summary>Initializes the shared cargo ledger and reserves deliveries before either circuit search.</summary>
    */
    private static (CircuitState State, List<TradeRow> Mandatory, long MainSlots) PrepareDeparture(CircuitInput input)
    {
        long mainSlots = input.Cargo.Sum(lot => (long)lot.OccupiedMainSlots) + input.FreeSlots;
        var mandatory = Plan(input.Cargo, input.Stops, input.FreeSlots, input.Cash, input.Contracts, input.Day,
            out _, input.Provisions, mandatoryOnly: true);
        var start = new CircuitState { Cash = input.Cash, FreeSlots = input.FreeSlots,
            DeparturePurchases = input.DeparturePurchases, DepartureSalePrices = input.DepartureSalePrices };
        foreach (var lot in input.Cargo)
        {
            start.Cargo.Add(lot.GoodsId, new CargoBalance(lot.Units, lot.MainUnits, lot.OccupiedMainSlots, lot.StackSize));
            start.Saleable.Add(lot.GoodsId, lot.Supply ? 0 : lot.MainUnits);
        }
        PlanDeliveries(input.Contracts, input.Stops, start.Saleable, new List<TradeRow>(), input.Day);
        return (start, mandatory, mainSlots);
    }

    private static long EndingRankedCash(IReadOnlyList<TradeRow> rows, int startingCash) =>
        (rows.Count == 0 ? startingCash : rows[^1].TotalCash) -
        rows.Sum(row => row.RankedProceeds is long proceeds ? row.Total - proceeds : 0L);

    private static bool IsScheduledOrder(TradeRow row) =>
        row.Purchase.HasValue || row.Accept.HasValue || IsCarriedSale(row);

    /**
        <summary>Reconstructs the ordered trade rows from the linked plan history.</summary>
    */
    private static List<TradeRow> ReadPlanRows(CircuitState state)
    {
        var rows = new List<TradeRow>();
        for (var step = state.Last; step != null; step = step.Previous) rows.Add(step.Row);
        rows.Reverse();
        return rows;
    }

    private static long OccupiedSlotMovement(IReadOnlyList<TradeRow> rows, CircuitInput input, long mainSlots)
    {
        int nextRow = 0;
        int free = input.FreeSlots;
        long occupied = 0;
        for (int stop = 0; stop < input.Stops.Count - 1; stop++)
        {
            while (nextRow < rows.Count && rows[nextRow].StopIndex <= stop)
                free = rows[nextRow++].FreeMainSlots ?? free;
            occupied += Math.Max(0, mainSlots - free) * MovementBetween(input.Stops, stop, stop + 1);
        }
        return occupied;
    }

    private static bool Outranks(CircuitState candidate, CircuitState current) =>
        candidate.RankedCash > current.RankedCash ||
        (candidate.RankedCash == current.RankedCash && candidate.SlotMovement < current.SlotMovement);

    private static bool HasLocalPurchase(PlanStep last, string goodsId = null, int units = 0)
    {
        for (var step = last; step != null; step = step.Previous)
            if (step.Row.StopIndex == 0 && step.Row.Purchase.HasValue &&
                (goodsId == null || (step.Row.GoodsId == goodsId && step.Row.Units == units))) return true;
        return false;
    }

    private static EarlierResale? FindEarlierResale(PlanStep last, IReadOnlyList<Stop> stops, ResaleOption[][] localOptions)
    {
        EarlierResale? best = null;
        for (var step = last; step != null; step = step.Previous)
        {
            var row = step.Row;
            if (row.StopIndex != 0 || row.Purchase is not { } purchase) continue;
            var options = localOptions.First(group => group[0].Product.Id == row.GoodsId);
            var planned = options.First(option => option.Destination == purchase.ResaleStopIndex);
            foreach (var option in options)
            {
                if (option.Destination >= planned.Destination || option.RankedMargin(row.Units) <= 0) continue;
                // Use the existing quote haircut as the uncertainty allowance for this lot alone.
                long allowance = Math.Max(planned.QuoteDiscount(row.Units), option.QuoteDiscount(row.Units));
                if (planned.RankedProceeds(row.Units) - option.RankedProceeds(row.Units) > allowance) continue;
                long saved = MovementBetween(stops, option.Destination, planned.Destination) * Stacks(row.Units, row.StackSize);
                if (saved > 0 && (best == null || saved > best.Value.SlotMovementSaved))
                    best = new EarlierResale(option, row.Units, allowance, saved);
            }
        }
        return best;
    }

    /**
        <summary>Expands candidate ledgers in itinerary order and prunes them at each decision to keep calculation time bounded.</summary>
    */
    private static CircuitState SearchCircuit(CircuitInput input, CircuitState start, long mainSlots, bool provisionsCovered,
        ILookup<int, TradeRow> fixedRows, IReadOnlyList<TradeRow> mandatory, string[] originalGoods,
        Dictionary<string, SaleOutlet[]>[] bestRemainingSale, ResaleOption[][][] purchases,
        List<PurchaseProbe> probes, bool deferLocalBuys, ResaleOption? earlierResale, int firstStop, CancellationToken cancellation)
    {
        var stops = input.Stops;
        var states = new List<CircuitState> { start };
        var earlierOptions = earlierResale is { } resale ? new[] { resale } : null;

        for (int stopIndex = firstStop; stopIndex < stops.Count; stopIndex++)
        {
            cancellation.ThrowIfCancellationRequested();
            var stop = stops[stopIndex];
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
            foreach (string good in originalGoods)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!SalePrices(stop).TryGetValue(good, out var quote) || quote.PerUnit <= 0) continue;
                decimal rankedUnitPrice = RankSalePrice(quote, stop, input.MarketStockLifetime);
                var candidates = new List<CircuitState>();
                foreach (var state in states) candidates.AddRange(SaleChoices(state, stop, stopIndex, good, quote, rankedUnitPrice));
                states = KeepBest(candidates, remainingPrices, buyingStops, laterProbes, laterMandatory);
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
                    foreach (var state in states) candidates.AddRange(MissionChoices(state, stop, offer, destination));
                    states = KeepBest(candidates, remainingPrices, buyingStops, laterProbes, laterMandatory);
                }
            }

            if (!deferLocalBuys || stopIndex > 0)
            {
                foreach (var options in purchases[stopIndex])
                {
                    cancellation.ThrowIfCancellationRequested();
                    bool required = stopIndex == 0 && earlierOptions != null && options[0].Product.Id == earlierOptions[0].Product.Id;
                    var destinations = required ? earlierOptions : options;
                    var candidates = new List<CircuitState>();
                    foreach (var state in states) candidates.AddRange(PurchaseChoices(state, stops, stopIndex, destinations, required));
                    if (candidates.Count == 0) return null;
                    states = KeepBest(candidates, remainingPrices, buyingStops, laterProbes, laterMandatory);
                }
            }

            if (stopIndex + 1 == stops.Count) continue;
            long distance = MovementBetween(stops, stopIndex, stopIndex + 1);
            foreach (var state in states)
                state.SlotMovement += Math.Max(0, mainSlots - state.FreeSlots) * distance;
        }

        return states.OrderByDescending(state => state.RankedCash)
            .ThenBy(state => state.SlotMovement).First();
    }

    private static int Stacks(int units, int stack) =>
        stack > 0 ? (int)((units + (long)stack - 1) / stack) : 0;

    private static int FindStop(IReadOnlyList<Stop> stops, string market, int first)
    {
        for (int i = first; i < stops.Count; i++)
            if (stops[i].MarketId == market) return i;
        return -1;
    }

    private static long MovementBetween(IReadOnlyList<Stop> stops, int origin, int destination) =>
        stops[origin].Movement is long from && stops[destination].Movement is long to
            ? Math.Max(1, to - from) : Math.Max(1, destination - origin);

    private static Dictionary<string, SaleOutlet[]>[] RemainingSaleOutlets(IReadOnlyList<Stop> stops, IEnumerable<string> goods,
        int marketCycle)
    {
        var result = new Dictionary<string, SaleOutlet[]>[stops.Count];
        var remaining = new Dictionary<string, SaleOutlet[]>();
        for (int i = stops.Count - 1; i >= 0; i--)
        {
            result[i] = new Dictionary<string, SaleOutlet[]>(remaining);
            foreach (string good in goods)
            {
                if (SalePrices(stops[i]).TryGetValue(good, out var quote) && quote.PerUnit > 0)
                {
                    var outlet = new SaleOutlet(stops[i].MarketId, RankSalePrice(quote, stops[i], marketCycle));
                    var known = remaining.GetValueOrDefault(good) ?? Array.Empty<SaleOutlet>();
                    if (known.Any(item => item.Market == outlet.Market && item.UnitPrice >= outlet.UnitPrice)) continue;
                    remaining[good] = known.Where(item => item.Market != outlet.Market).Append(outlet)
                        .OrderByDescending(item => item.UnitPrice).ToArray();
                }
            }
        }
        return result;
    }

    /**
        <summary>Retains high estimated-value candidates plus alternatives with cash, spare capacity or access to later purchase opportunities.</summary>
    */
    private static List<CircuitState> KeepBest(List<CircuitState> candidates, Dictionary<string, SaleOutlet[]> remainingPrices,
        IReadOnlyList<int> buyingStops, IReadOnlyList<PurchaseProbe> probes, IReadOnlyList<TradeRow> mandatory)
    {
        if (candidates.Count <= CircuitWidth) return candidates;
        var ranked = candidates.Select(state => (State: state, Value: PotentialCash(state, remainingPrices)))
            .OrderByDescending(candidate => candidate.Value).ThenBy(candidate => candidate.State.SlotMovement).ToList();
        int rotationCount = probes.Count > 0 ? RotationAlternatives : 0;
        int preferredCount = CircuitWidth - 2 - buyingStops.Count - rotationCount;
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
        if (rotationCount > 0)
        {
            // Compare the largest missed opportunity. Adding the margins would count trades that might share cargo space.
            var missedMargin = new long[ranked.Count];
            var margin = new long[ranked.Count];
            foreach (var probe in probes)
            {
                long attainable = 0;
                for (int i = 0; i < ranked.Count; i++)
                {
                    margin[i] = FuturePurchaseMargin(ranked[i].State, probe, mandatory, arrivingGoods);
                    attainable = Math.Max(attainable, margin[i]);
                }
                for (int i = 0; i < ranked.Count; i++)
                    missedMargin[i] = Math.Max(missedMargin[i], attainable - margin[i]);
            }
            foreach (int i in Enumerable.Range(0, ranked.Count).OrderByDescending(i => ranked[i].Value - missedMargin[i]))
            {
                if (best.Contains(ranked[i].State)) continue;
                best.Add(ranked[i].State);
                if (--rotationCount == 0) break;
            }
        }
        foreach (var (state, _) in ranked.Skip(preferredCount))
        {
            if (best.Count >= CircuitWidth) break;
            if (!best.Contains(state)) best.Add(state);
        }
        return best;
    }

    private static long FuturePurchaseMargin(CircuitState state, PurchaseProbe probe,
        IReadOnlyList<TradeRow> mandatory, Dictionary<string, int> arrivingGoods)
    {
        var product = probe.Option.Product;
        int available = product.ComparisonQuantity - state.Bought.GetValueOrDefault((probe.Market, product.Id));
        long saleRoom = (long)product.StackSize * MaxMarketStacks -
            state.Sold.GetValueOrDefault((probe.Destination, product.Id));
        int limit = (int)Math.Min(Math.Min(available, saleRoom),
            int.MaxValue / Math.Max(product.BuyPrice, probe.Option.Quote.PerUnit));
        if (limit <= 0) return 0;

        state.Cargo.TryGetValue(product.Id, out var balance);
        // Future fixed rows are deliveries. They and booked shipments can only release room and bring in cash.
        long currentCapacity = ((long)balance.Slots + state.FreeSlots) * product.StackSize - balance.MainUnits;
        if (currentCapacity >= limit && state.Cash >= product.PurchaseCost(limit))
            return probe.Option.RankedMargin(limit);

        int slots = SpaceAtPurchase(state, probe.Origin, mandatory, arrivingGoods, out long cash);
        int released = arrivingGoods.GetValueOrDefault(product.Id);
        int remaining = Math.Max(0, balance.MainUnits - released);
        int occupied = released > 0 ? Math.Min(balance.Slots, Stacks(remaining, product.StackSize)) : balance.Slots;
        long capacity = ((long)occupied + slots) * product.StackSize - remaining;
        int units = product.AffordableQuantity((int)Math.Min(limit, capacity), cash);
        return units > 0 ? Math.Max(0, probe.Option.RankedMargin(units)) : 0;
    }

    private static int SpaceAtPurchase(CircuitState state, int stop, IReadOnlyList<TradeRow> mandatory,
        Dictionary<string, int> arrivingGoods, out long cash)
    {
        arrivingGoods.Clear();
        cash = state.Cash;
        foreach (var row in mandatory)
        {
            if (row.StopIndex > stop) break;
            cash += row.Total;
            if (row.After < row.Before)
                arrivingGoods[row.GoodsId] = arrivingGoods.GetValueOrDefault(row.GoodsId) + row.Units;
        }
        foreach (var shipment in state.Shipments)
        {
            if (shipment.Destination > stop) continue;
            if (shipment.Mission is { } mission)
            {
                cash += mission.Reward;
                foreach (var good in mission.Cargo)
                    arrivingGoods[good.GoodsId] = arrivingGoods.GetValueOrDefault(good.GoodsId) + good.Units;
            }
            else if (shipment.Resale is { } resale)
            {
                cash += (long)resale.Quote.PerUnit * shipment.Units;
                arrivingGoods[resale.Product.Id] = arrivingGoods.GetValueOrDefault(resale.Product.Id) + shipment.Units;
            }
        }

        int slots = state.FreeSlots;
        foreach (var (good, units) in arrivingGoods)
        {
            if (!state.Cargo.TryGetValue(good, out var balance) || balance.Stack <= 0) continue;
            slots += Math.Max(0, balance.Slots - Stacks(Math.Max(0, balance.MainUnits - units), balance.Stack));
        }
        return slots;
    }

    private static decimal PotentialCash(CircuitState state, Dictionary<string, SaleOutlet[]> remainingPrices)
    {
        decimal value = state.Cash - state.ResaleConfidenceAdjustment;
        foreach (var delivery in state.Shipments)
        {
            if (delivery.Mission is { } mission) value += mission.Reward;
            else if (delivery.Resale is { } resale)
                value += resale.RankedProceeds(delivery.Units);
        }
        foreach (var (good, units) in state.Saleable)
        {
            if (units <= 0 || !remainingPrices.TryGetValue(good, out var outlets)) continue;
            long perMarket = MaxMarketStacks * (long)state.Cargo[good].Stack;
            int remaining = units;
            foreach (var outlet in outlets)
            {
                int quantity = (int)Math.Min(remaining, perMarket - state.Sold.GetValueOrDefault((outlet.Market, good)));
                if (quantity <= 0) continue;
                value += quantity * outlet.UnitPrice;
                remaining -= quantity;
                if (remaining == 0) break;
            }
        }
        return value;
    }

    private static void ApplyMandatory(CircuitState state, TradeRow row)
    {
        if (row.Buy.HasValue)
        {
            // Provision quantities exclude stock reserved for active missions.
            if (row.Units > 0 && row.GoodsId != null) state.ChangeCargo(row.GoodsId, row.Units, row.StackSize);
        }
        else if (row.After < row.Before)
        {
            int before = state.ChangeCargo(row.GoodsId, -row.Units, row.StackSize);
            row = row with { Before = before };
            if (row.SupplyPrerequisite)
            {
                state.Saleable[row.GoodsId] = Math.Max(0, state.Saleable.GetValueOrDefault(row.GoodsId) - row.Units);
                state.Sold[(row.MarketId, row.GoodsId)] = row.Units;
            }
        }
        state.AddRow(row);
    }

    private static IEnumerable<CircuitState> SaleChoices(CircuitState state, Stop stop, int index, string good, Price quote,
        decimal rankedUnitPrice, int? fixedUnits = null)
    {
        yield return state;
        // A confirmed purchase at this visit cannot justify an immediate commercial sale at a loss.
        // Mandatory supply funding and faction turn-ins are handled separately.
        if (index == 0 && state.DeparturePurchases != null &&
            state.DeparturePurchases.TryGetValue(good, out var receipt) && quote.PerUnit <= receipt.UnitCost)
            yield break;
        if (!state.Cargo.TryGetValue(good, out var balance) || balance.Stack <= 0) yield break;
        var key = (stop.MarketId, good);
        int used = state.Sold.GetValueOrDefault(key);
        int maximum = (int)Math.Min(state.Saleable.GetValueOrDefault(good), MaxMarketStacks * (long)balance.Stack - used);
        if (fixedUnits is int exact && (exact <= 0 || exact > maximum)) yield break;
        foreach (int units in fixedUnits is int quantity ? new[] { quantity } : LotSizes(maximum, balance.Stack))
        {
            long proceeds = (long)units * quote.PerUnit;
            if (proceeds > int.MaxValue) continue;
            var sale = state.Copy();
            sale.Sold[key] = used + units;
            sale.Saleable[good] -= units;
            int before = sale.ChangeCargo(good, -units, balance.Stack);
            long rankedProceeds = (long)(rankedUnitPrice * units);
            sale.ResaleConfidenceAdjustment += proceeds - rankedProceeds;
            sale.AddRow(new TradeRow(good, stop.MarketId, index, units, balance.Stack, before, quote.PerUnit, quote.Age,
                1, (int)proceeds, null, PriceAgeOnArrival: PriceAgeOnArrival(quote, stop), RankedProceeds: rankedProceeds));
            yield return sale;
        }
    }

    private static IEnumerable<int> LotSizes(int maximum, int stack)
    {
        if (maximum <= 0) yield break;
        yield return maximum;
        if (maximum > stack) yield return stack;
    }

    private static IEnumerable<int> PurchaseLotSizes(int maximum, int stack, CargoBalance balance)
    {
        foreach (int quantity in LotSizes(maximum, stack)) yield return quantity;
        if (maximum <= 0) yield break;

        // Compare filling existing stacks with opening another slot, and with filling that slot completely.
        long partialRoom = (long)balance.Slots * stack - balance.MainUnits;
        if (partialRoom <= 0) yield break;
        if (partialRoom < maximum && partialRoom != stack) yield return (int)partialRoom;
        if (partialRoom + stack < maximum) yield return (int)(partialRoom + stack);
    }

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
            yield return group;
    }

    /**
        <summary>Enumerates feasible purchase quantities and destinations within available cash, stock and cargo space.</summary>
    */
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
        // After confirmation the order is finished, except for any quantity the player chose to leave unbought.
        if (index == 0 && state.DeparturePurchases != null && state.DeparturePurchases.TryGetValue(product.Id, out var receipt) &&
            product.UnitBuyPrice(1) >= receipt.UnitCost)
            maximum = Math.Min(maximum, Math.Max(0, receipt.Remaining - used));
        foreach (var option in options)
        {
            var saleKey = (stops[option.Destination].MarketId, product.Id);
            int reserved = state.Sold.GetValueOrDefault(saleKey);
            int unitsAtDestination = (int)Math.Min(maximum, MaxMarketStacks * (long)product.StackSize - reserved);
            if (fixedUnits > unitsAtDestination) continue;
            var quantities = fixedUnits is int exact ? new[] { exact }
                : PurchaseLotSizes(unitsAtDestination, product.StackSize, balance);
            foreach (int units in quantities)
            {
                long cost = product.PurchaseCost(units);
                if (index == 0 && state.DepartureSalePrices != null &&
                    state.DepartureSalePrices.TryGetValue(product.Id, out decimal salePrice) &&
                    product.UnitBuyPrice(units) >= salePrice) continue;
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

    private static IEnumerable<CircuitState> MissionChoices(CircuitState state, Stop stop, MissionOffer offer, int destination)
    {
        yield return state;
        if (state.Shipments.Any(shipment => shipment.Mission?.FactionId == offer.FactionId)) yield break;
        var accept = state.Copy();
        foreach (var goods in offer.Cargo)
            accept.ChangeCargo(goods.GoodsId, goods.Units, goods.StackSize);
        if (accept.FreeSlots < 0) yield break;
        accept.Shipments.Add(new Shipment(destination, null, 0, offer));
        accept.AddRow(new TradeRow(null, stop.MarketId, 0, 0, 0, 0, 0, 0, 0, 0, null,
            Accept: new MissionAcceptance(offer.Instance, offer.FactionId, offer.FactionName, offer.Destination,
                offer.Reward, offer.Cargo, null, offer.Deadline, offer.RouteDays, offer.Reputation)));
        yield return accept;
    }

    private static void DeliverShipments(CircuitState state, Stop stop, int index, int day)
    {
        foreach (var shipment in state.Shipments.Where(shipment => shipment.Destination == index))
        {
            if (shipment.Mission is { } mission)
            {
                int deadline = day > 0 && mission.Deadline > 0
                    ? (int)Math.Min(int.MaxValue, (long)day + mission.Deadline) : 0;
                for (int i = 0; i < mission.Cargo.Count; i++)
                {
                    var goods = mission.Cargo[i];
                    int before = state.ChangeCargo(goods.GoodsId, -goods.Units, goods.StackSize);
                    int reward = i == mission.Cargo.Count - 1 ? mission.Reward : 0;
                    state.AddRow(new TradeRow(goods.GoodsId, stop.MarketId, index, goods.Units, goods.StackSize, before,
                        0, 0, 0, reward, null, TurnIn: new Delivery(mission.FactionName, null, deadline, i == 0,
                            mission.FactionId, mission.Instance, Projected: true)));
                }
            }
            else if (shipment.Resale is { } resale)
            {
                var product = resale.Product;
                long rankedProceeds = resale.RankedProceeds(shipment.Units);
                int proceeds = resale.Quote.PerUnit * shipment.Units;
                state.ResaleConfidenceAdjustment += proceeds - rankedProceeds;
                int before = state.ChangeCargo(product.Id, -shipment.Units, product.StackSize);
                state.AddRow(new TradeRow(product.Id, stop.MarketId, index, shipment.Units, product.StackSize, before,
                    resale.Quote.PerUnit, resale.Quote.Age, 1, proceeds, null,
                    PriceAgeOnArrival: PriceAgeOnArrival(resale.Quote, stop), PurchaseMarket: shipment.PurchaseMarket,
                    RankedProceeds: rankedProceeds));
            }
        }
        state.Shipments.RemoveAll(shipment => shipment.Destination == index);
    }

}
