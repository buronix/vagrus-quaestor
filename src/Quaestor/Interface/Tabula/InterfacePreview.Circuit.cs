using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private TradePlanner.CircuitInput circuitInput;
    private List<TradePlanner.TradeRow> circuitRows;
    private int circuitOffRoute;
    private bool circuitSearchFailed;
    private readonly record struct CircuitResult(List<TradePlanner.TradeRow> Rows, TradePlanner.CircuitTiming Timing, double WorkerMs);
    private Task<CircuitResult> circuitSearch;
    private CancellationTokenSource circuitCancellation;
    private long circuitQueuedAt;
    private long tabulaCalculationShownAt;
    private CircuitResult? timedCircuit;
    private (string Market, string Good, int Units, int CashChange)? plannedTradeReceipt;
    private (IntPtr Instance, bool Accepted)? plannedMissionReceipt;
    private string tradeVisitMarket;
    private int tradeVisitDay;
    private readonly Dictionary<string, (int Units, decimal UnitCost, int Remaining)> visitPurchases = new();
    private readonly Dictionary<string, decimal> visitSales = new();

    /**
        <summary>Reuses compatible results or queues a managed background calculation for the current route.</summary>
        <returns>Actionable rows when ready; null while calculating or unavailable.</returns>
    */
    private List<TradePlanner.TradeRow> GetCircuitRows(TradePlanner.CircuitInput input,
        IReadOnlyList<TradePlanner.CargoLot> cargo, IReadOnlyList<TradePlanner.Stop> stops, int? freeSlots,
        int cash, IReadOnlyList<TradePlanner.Contract> contracts, int day, out TabulaResult result, out int offRoute)
    {
        result = TabulaResult.Ready;
        offRoute = 0;
        if (input == null)
        {
            ForgetCircuit();
            result = TabulaResult.Unavailable;
            return null;
        }
        if (stops.Count == 0)
        {
            ForgetCircuit();
            return TradePlanner.Plan(cargo, stops, freeSlots, cash, contracts, day, out offRoute, provisions,
                marketCycle: MarketTweak.GenerateMarketAfterDays);
        }

        if (!SameCircuitInput(circuitInput, input))
        {
            if (!TryAdvanceMission(input) && !TryAdvanceCircuit(input)) ForgetCircuit();
            circuitInput = input;
        }
        plannedTradeReceipt = null;
        plannedMissionReceipt = null;
        if (circuitRows == null && circuitSearch == null && !circuitSearchFailed)
        {
            TradePlanner.Plan(cargo, stops, freeSlots, cash, contracts, day, out circuitOffRoute, provisions,
                mandatoryOnly: true);
            circuitCancellation = new CancellationTokenSource();
            var token = circuitCancellation.Token;
            circuitQueuedAt = Stopwatch.GetTimestamp();
            circuitSearch = Task.Run(() =>
            {
                var clock = Stopwatch.StartNew();
                var rows = TradePlanner.PlanCircuit(input, token, out var timing);
                return new CircuitResult(rows, timing, clock.Elapsed.TotalMilliseconds);
            }, token);
        }
        if (circuitSearch is { IsCompleted: true })
        {
            try
            {
                var completed = circuitSearch.GetAwaiter().GetResult();
                circuitRows = completed.Rows;
                if (completed.Timing.AlternativeError is { } alternativeError)
                    ReportInterfaceReadError("evaluating the alternate trade plan", alternativeError);
                if (traceTabulaTiming || traceTabulaSnapshot) timedCircuit = completed;
            }
            catch (Exception error)
            {
                ReportInterfaceReadError("planning a Cursus circuit", error);
                circuitSearchFailed = true;
            }
            PauseCircuitSearch();
        }
        offRoute = circuitOffRoute;
        if (circuitRows != null) return BindCircuitActions(circuitRows, input);
        result = circuitSearchFailed ? TabulaResult.Unavailable : TabulaResult.Calculating;
        return null;
    }

    private void PauseCircuitSearch()
    {
        if (circuitSearch == null) return;
        circuitCancellation.Cancel();
        // A cancelled or superseded worker only owns copied managed data.
        _ = circuitSearch.ContinueWith(new Action<Task<CircuitResult>>(ObserveCircuitFailure),
            TaskContinuationOptions.OnlyOnFaulted);
        circuitSearch = null;
        circuitCancellation.Dispose();
        circuitCancellation = null;
    }

    private static void ObserveCircuitFailure(Task<CircuitResult> task) => _ = task.Exception;

    private void PublishCircuitDiagnostics()
    {
        if (timedCircuit is not { } result || circuitInput == null) return;
        timedCircuit = null;
        if (traceTabulaTiming)
        {
            long finished = Stopwatch.GetTimestamp();
            double readyMs = (finished - circuitQueuedAt) * 1000d / Stopwatch.Frequency;
            double modalMs = tabulaCalculationShownAt == 0 ? 0 :
                (finished - Math.Max(circuitQueuedAt, tabulaCalculationShownAt)) * 1000d / Stopwatch.Frequency;
            var timing = result.Timing;
            string winner = timing.SelectedCargoReuse ? "CarriedCargoReuse" : timing.SelectedReview ? "WinningPlanReview" :
                timing.SelectedWaiting ? "GroupedWaiting" : timing.SelectedSlotReuse ? "SlotReuseSearch" : "PrimarySearch";
            log.LogInfo(FormattableString.Invariant(
                $"QUAESTOR_TABULA_TIMING day={circuitInput.Day} stops={circuitInput.Stops.Count} rows={result.Rows.Count} winner={winner} primarySearchMs={timing.PrimarySearchMs:F1} slotReuseSearchMs={timing.SlotReuseSearchMs:F1} replayMs={timing.ReplayMs:F1} waitingMs={timing.WaitingMs:F1} reviewMs={timing.ReviewMs:F1} workerMs={result.WorkerMs:F1} readyMs={readyMs:F1} modalMs={modalMs:F1} gain={timing.Gain} savedSlotMp={timing.SavedSlotMovement}"));
        }
        if (traceTabulaSnapshot) TraceTabulaSnapshot(circuitInput, result.Rows);
    }

    private void ForgetCircuit()
    {
        PauseCircuitSearch();
        circuitInput = null;
        circuitRows = null;
        circuitSearchFailed = false;
        timedCircuit = null;
        tabulaCalculationShownAt = 0;
        plannedTradeReceipt = null;
        plannedMissionReceipt = null;
    }

    /**
        <summary>Records the actual settlement trade and, when applicable, the completed Tabula order.</summary>
    */
    private void RecordPlannedTrade(string market, string good, int units, int cashChange, int remainingPurchase = 0)
    {
        if (tradeTab == TradeTab.Tabula && quaestoriumOpen && cashChange != 0)
        {
            plannedTradeReceipt = (market, good, units, cashChange);
            if (units > 0 && circuitRows != null)
            {
                int plannedUnits = circuitRows.Where(row => row.StopIndex == 0 && row.MarketId == market &&
                    row.GoodsId == good && row.Purchase.HasValue).Sum(row => row.Units);
                if (plannedUnits > 0) remainingPurchase = Math.Max(0, plannedUnits - units);
            }
        }
        UpdateTradeVisit();
        tradeVisitMarket = market;
        tradeVisitDay = Calendar.Instance?.DayStamp ?? -1;
        visitPurchases.TryGetValue(good, out var previous);
        if (units > 0 && cashChange < 0)
            visitPurchases[good] = (previous.Units + units, Math.Max(previous.UnitCost, -(decimal)cashChange / units), remainingPurchase);
        else if (units < 0 && cashChange > 0)
        {
            decimal price = (decimal)cashChange / -units;
            visitSales[good] = visitSales.TryGetValue(good, out var previousPrice) ? Math.Min(price, previousPrice) : price;
            int remaining = previous.Units + units;
            if (remaining <= 0) visitPurchases.Remove(good);
            else visitPurchases[good] = (remaining, previous.UnitCost, previous.Remaining);
        }
    }

    /**
        <summary>Expires confirmed trade prices when the caravan leaves the settlement or advances the day.</summary>
    */
    private void UpdateTradeVisit()
    {
        if ((visitPurchases.Count > 0 || visitSales.Count > 0) && (tradeVisitMarket != CurrentActionMarket() ||
            tradeVisitDay != (Calendar.Instance?.DayStamp ?? -1)))
        {
            visitPurchases.Clear();
            visitSales.Clear();
        }
    }

    /**
        <summary>Copies only the trade evidence belonging to the settlement and day being saved.</summary>
    */
    private RouteCheckpointStore.TradeVisit CaptureTradeVisit(string node, int day, bool inSettlement)
    {
        if (!inSettlement || node != tradeVisitMarket || day != tradeVisitDay ||
            (visitPurchases.Count == 0 && visitSales.Count == 0)) return null;
        return new RouteCheckpointStore.TradeVisit
        {
            Market = tradeVisitMarket,
            Day = tradeVisitDay,
            Purchases = visitPurchases.ToDictionary(item => item.Key, item =>
                new RouteCheckpointStore.VisitPurchase(item.Value.Units, item.Value.UnitCost, item.Value.Remaining)),
            Sales = new Dictionary<string, decimal>(visitSales)
        };
    }

    /**
        <summary>Restores confirmed orders only when the loaded checkpoint matches the active visit.</summary>
    */
    private void RestoreTradeVisit(RouteCheckpointStore.TradeVisit trades)
    {
        if (trades == null || !trades.Matches(CurrentActionMarket(), Calendar.Instance?.DayStamp ?? -1)) return;
        tradeVisitMarket = trades.Market;
        tradeVisitDay = trades.Day;
        foreach (var (good, purchase) in trades.Purchases)
            visitPurchases[good] = (purchase.Units, purchase.UnitCost, purchase.Remaining);
        foreach (var (good, price) in trades.Sales) visitSales[good] = price;
    }

    /**
        <summary>Reuses the validated remainder of a plan when a completed action matches the predicted state.</summary>
    */
    private bool TryAdvanceCircuit(TradePlanner.CircuitInput current)
    {
        var previous = circuitInput;
        if (plannedTradeReceipt is not { } receipt || previous == null ||
            circuitRows is not { Count: > 0 } rows || rows[0] is not { StopIndex: 0 } action ||
            action.MarketId != receipt.Market || action.GoodsId != receipt.Good || action.Before == action.After ||
            action.After - action.Before != receipt.Units || (action.Total < 0) != (receipt.CashChange < 0) ||
            (action.Purchase.HasValue && action.Total != receipt.CashChange) ||
            action.TurnIn.HasValue || rows.Skip(1).Any(row => row.GoodsId == receipt.Good && row.MarketId == receipt.Market &&
                (row.StopIndex == 0 || !UnchangedReturnSale(previous, current, row))) ||
            current.Cash != (long)previous.Cash + receipt.CashChange || current.FreeSlots != action.FreeMainSlots ||
            CargoUnits(current, receipt.Good) != (long)CargoUnits(previous, receipt.Good) + receipt.Units ||
            !SameCircuitInput(previous, current, receipt.Good, receipt.Market, action.Buy.HasValue)) return false;

        long adjustment = (long)receipt.CashChange - action.Total;
        if (rows.Skip(1).Any(row => row.TotalCash + adjustment < 0)) return false;
        circuitRows = rows.Skip(1).Select(row => row with { TotalCash = row.TotalCash + adjustment }).ToList();
        return true;
    }

    /**
        <summary>Checks the quote for a scheduled sale on a later visit to the same market.</summary>
    */
    private static bool UnchangedReturnSale(TradePlanner.CircuitInput previous, TradePlanner.CircuitInput current,
        TradePlanner.TradeRow row)
    {
        if (!row.RankedProceeds.HasValue || row.StopIndex >= current.Stops.Count) return false;
        var oldStop = previous.Stops[row.StopIndex];
        var newStop = current.Stops[row.StopIndex];
        var oldPrices = oldStop.LivePrices ?? oldStop.Prices;
        var newPrices = newStop.LivePrices ?? newStop.Prices;
        return oldPrices != null && newPrices != null && oldPrices.TryGetValue(row.GoodsId, out var oldPrice) &&
            newPrices.TryGetValue(row.GoodsId, out var newPrice) && oldPrice == newPrice;
    }

    private static int CargoUnits(TradePlanner.CircuitInput input, string good) =>
        input.Cargo.FirstOrDefault(lot => lot.GoodsId == good).Units;

    /**
        <summary>Compares the inputs that affect route recommendations before allowing a cached result to be reused.</summary>
    */
    private static bool SameCircuitInput(TradePlanner.CircuitInput left, TradePlanner.CircuitInput right,
        string tradedGood = null, string tradedMarket = null, bool suppliesPurchased = false,
        bool ignoreOfferEligibility = false)
    {
        if (left == null || left.Day != right.Day || left.MarketStockLifetime != right.MarketStockLifetime ||
            left.Stops.Count != right.Stops.Count) return false;
        if (!SameMarketData(left.DeparturePurchases, right.DeparturePurchases, tradedGood)) return false;
        if (!SameMarketData(left.DepartureSalePrices, right.DepartureSalePrices, tradedGood)) return false;
        if (tradedGood == null && (left.Cash != right.Cash || left.FreeSlots != right.FreeSlots)) return false;
        if (suppliesPurchased)
        {
            if (right.Provisions.NeedsProvisions ||
                left.Provisions with
                {
                    Stock = right.Provisions.Stock,
                    Price = right.Provisions.Price,
                    Usable = right.Provisions.Usable,
                    MainSupplyUnits = right.Provisions.MainSupplyUnits,
                    PartialRoom = right.Provisions.PartialRoom
                } != right.Provisions) return false;
        }
        else if (left.Provisions != right.Provisions) return false;

        if (!left.Cargo.Where(lot => lot.GoodsId != tradedGood).SequenceEqual(right.Cargo.Where(lot => lot.GoodsId != tradedGood)) ||
            left.Contracts.Count != right.Contracts.Count || left.Offers.Count != right.Offers.Count) return false;
        if (!left.Contracts.Zip(right.Contracts).All(pair => (pair.First with { Goods = pair.Second.Goods }) == pair.Second &&
            pair.First.Goods.SequenceEqual(pair.Second.Goods))) return false;
        if (!left.Offers.Zip(right.Offers).All(pair =>
        {
            var (oldOffer, newOffer) = pair;
            if (tradedGood != null || ignoreOfferEligibility) oldOffer = oldOffer with { CanTake = newOffer.CanTake };
            return (oldOffer with { Cargo = newOffer.Cargo }) == newOffer && oldOffer.Cargo.Count == newOffer.Cargo.Count &&
                oldOffer.Cargo.Zip(newOffer.Cargo).All(goods => tradedGood == null && !ignoreOfferEligibility ? goods.First == goods.Second :
                    (goods.First with { ShortOnSpace = goods.Second.ShortOnSpace }) == goods.Second);
        })) return false;
        for (int i = 0; i < left.Stops.Count; i++)
        {
            var from = left.Stops[i];
            var to = right.Stops[i];
            if (from.MarketId != to.MarketId || from.Movement != to.Movement || from.Days != to.Days ||
                (from.Supplies != to.Supplies && !(suppliesPurchased && to.MarketId == tradedMarket))) return false;
            string ignore = from.MarketId == tradedMarket ? tradedGood : null;
            if (!SameMarketData(from.Prices, to.Prices, ignore) || !SameMarketData(from.LivePrices, to.LivePrices, ignore) ||
                !SameMarketData(from.Stock, to.Stock, ignore, (a, b) => (a with { BuyQuantity = 0 }) == (b with { BuyQuantity = 0 })))
                return false;
        }
        return true;
    }

    private static bool SameMarketData<T>(IReadOnlyDictionary<string, T> left, IReadOnlyDictionary<string, T> right,
        string ignore, Func<T, T, bool> equal = null) where T : struct
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return left == right;
        int leftCount = left.Count - (ignore != null && left.ContainsKey(ignore) ? 1 : 0);
        int rightCount = right.Count - (ignore != null && right.ContainsKey(ignore) ? 1 : 0);
        if (leftCount != rightCount) return false;
        foreach (var (key, value) in left)
            if (key != ignore && (!right.TryGetValue(key, out var other) ||
                !(equal?.Invoke(value, other) ?? EqualityComparer<T>.Default.Equals(value, other)))) return false;
        return true;
    }

    private static List<TradePlanner.TradeRow> BindCircuitActions(
        List<TradePlanner.TradeRow> rows, TradePlanner.CircuitInput input)
    {
        var result = new List<TradePlanner.TradeRow>(rows.Count);
        var local = input.Stops[0];
        var stock = local.Stock;
        var offers = input.Offers.ToDictionary(offer => offer.Instance);
        bool readyTurnIn = rows.Any(row => row.StopIndex == 0 && row.TurnIn is { Pending: null, Projected: false });
        var saleable = input.Cargo.ToDictionary(lot => lot.GoodsId, lot => lot.MainUnits);
        foreach (var contract in input.Contracts)
            foreach (var goods in contract.Goods)
                saleable[goods.GoodsId] = Math.Max(0, saleable.GetValueOrDefault(goods.GoodsId) - goods.Units);
        foreach (var step in rows)
        {
            var row = step;
            bool localRow = row.StopIndex == 0 && local.LivePrices != null;
            if (row.Purchase is { } purchase)
            {
                bool enabled = localRow && !input.Provisions.NeedsProvisions &&
                    stock != null && stock.TryGetValue(row.GoodsId, out var product) && product.CanBuy(row.Units);
                row = row with { Purchase = purchase with { CanBuy = enabled } };
            }
            else if (row.Accept is { } accept)
            {
                offers.TryGetValue(accept.Instance, out var offer);
                string pending = input.Provisions.NeedsProvisions ? "Buy departure supplies first" :
                    offer.Instance == IntPtr.Zero ? "Check faction board" :
                    offer.Cargo.Any(goods => goods.ShortOnSpace) ? "Free main slots first" :
                    offer.CanTake ? null : "Check faction board";
                row = row with
                {
                    Accept = accept with
                    {
                        Pending = pending,
                        Cargo = offer.Instance == IntPtr.Zero ? accept.Cargo : offer.Cargo
                    }
                };
            }
            else if (row.Buy is { } supply)
            {
                var budget = input.Provisions;
                bool enabled = localRow && !readyTurnIn && row.Units > 0 && row.Units <= budget.Stock &&
                    (long)row.Units * budget.Price <= input.Cash &&
                    row.Units <= budget.PartialRoom + (long)budget.StackSize * input.FreeSlots;
                row = row with { Buy = supply with { CanBuy = enabled } };
            }
            else if (row.TurnIn == null)
                row = row with
                {
                    CanSell = localRow && local.LivePrices.ContainsKey(row.GoodsId) &&
                    saleable.GetValueOrDefault(row.GoodsId) >= row.Units
                };
            result.Add(row);
        }
        return result;
    }

    private bool CanSellCircuitRow(TradePlanner.TradeRow sale) => sale.CanSell ?? OrdinaryMarketBuys(sale.GoodsId);
}
