using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private const int ReviewedBottlenecks = 2;

    private readonly record struct PurchaseEdit(int RowIndex, int Destination, int Units);
    private readonly record struct ResaleEdit(PurchaseEdit Edit, decimal Value);
    private readonly record struct ContinuationTrial(int Through, PurchaseEdit First, PurchaseEdit? Second = null);

    /**
        <summary>Revisits destinations, quantities and deferred purchases on the already selected circuit plan.</summary>
        <returns>The best verified continuation found, or null when the original wins.</returns>
    */
    private static CircuitState ReviewWinningPlan(IReadOnlyList<TradeRow> rows, CircuitState replayedWinner,
        CircuitInput input, long mainSlots, Func<int, ILookup<int, TradeRow>, CircuitState> replay,
        Func<CircuitState, int, CircuitState> searchBpp, CancellationToken cancellation)
    {
        var trials = WinningPlanTrials(rows, input, cancellation);
        if (trials.Length == 0) return null;
        var original = replayedWinner ?? ReplayComparablePlan(rows, input, mainSlots, replay);
        if (original == null) return null;

        int lastStop = input.Stops.Count - 1;
        var supplyGoods = SupplyGoods(input);
        var best = original;
        EvaluateTrials(rows, trials);
        if (best == original) return null;

        var updated = ReadPlanRows(best);
        // A better continuation can introduce distant purchases that the first review never saw.
        // Check the earliest resale opportunity among those new purchases once.
        var priorOrders = rows.Where(row => row.Purchase.HasValue).Select(PurchaseKey).ToHashSet();
        var (updatedLots, free) = MeasurePurchaseOccupancy(updated, input);
        var newLots = updatedLots.Where(lot => !priorOrders.Contains(PurchaseKey(updated[lot.RowIndex]))).ToArray();
        var followUp = ResaleEdits(newLots, updated, input, free, earlier: true)
            .OrderBy(edit => updated[edit.Edit.RowIndex].StopIndex).ThenByDescending(edit => edit.Value).FirstOrDefault();
        if (followUp.Value > 0) EvaluateTrials(updated,
            new[] { new ContinuationTrial(updated[followUp.Edit.RowIndex].StopIndex, followUp.Edit) });
        return best;

        void EvaluateTrials(IReadOnlyList<TradeRow> reference, IEnumerable<ContinuationTrial> candidates)
        {
            foreach (var trial in candidates)
            {
                cancellation.ThrowIfCancellationRequested();
                var schedule = reference.TakeWhile(row => row.StopIndex <= trial.Through).Select((row, index) =>
                {
                    if (index == trial.First.RowIndex) return EditPurchase(row, trial.First, input.Stops);
                    if (trial.Second is { } second && index == second.RowIndex) return EditPurchase(row, second, input.Stops);
                    return row;
                }).Where(IsScheduledOrder).ToLookup(row => row.StopIndex);
                var prefix = replay(trial.Through, schedule);
                if (prefix == null) continue;

                best = VerifyBetterContinuation(original, best, searchBpp(prefix, trial.Through + 1), lastStop,
                    supplyGoods, replay);
                best = VerifyBetterContinuation(original, best, SlotReuseSearch.PlanCircuit(input, cancellation, prefix, trial.Through + 1),
                    lastStop, supplyGoods, replay);
            }
        }
    }

    private static (int Stop, string Good) PurchaseKey(TradeRow row) => (row.StopIndex, row.GoodsId);

    private static TradeRow EditPurchase(TradeRow row, PurchaseEdit edit, IReadOnlyList<Stop> route) =>
        edit.Units == 0 ? default : row with
        {
            Units = edit.Units,
            Purchase = row.Purchase.Value with
            {
                ResaleMarket = route[edit.Destination].MarketId,
                ResaleStopIndex = edit.Destination
            }
        };

    private static ContinuationTrial[] WinningPlanTrials(IReadOnlyList<TradeRow> rows, CircuitInput input,
        CancellationToken cancellation)
    {
        var (lots, free) = MeasurePurchaseOccupancy(rows, input);
        var byBottleneck = lots.Select(lot => (Lot: lot, Full: Array.FindIndex(free, lot.Origin,
                lot.Destination - lot.Origin, slots => slots <= 0)))
            .Where(item => item.Full >= 0).ToLookup(item => item.Full, item => item.Lot);
        var route = input.Stops;
        var trials = new List<ContinuationTrial>();
        foreach (var bottleneck in byBottleneck.OrderBy(group => group.Key).Take(ReviewedBottlenecks))
        {
            cancellation.ThrowIfCancellationRequested();
            int through = bottleneck.Key;
            // A wait leaves the capacity open through the full leg so both continuations must consider later purchases.
            var weakest = bottleneck.OrderBy(lot => lot.RankedProfit /
                    (decimal)(lot.AddedSlots * MovementBetween(route, through, lot.Destination)))
                .ThenByDescending(lot => lot.AddedSlots).First();
            var omitted = new PurchaseEdit(weakest.RowIndex, weakest.Destination, 0);
            trials.Add(new ContinuationTrial(through, omitted));

            var quantityLot = bottleneck.Where(lot => rows[lot.RowIndex].Units > rows[lot.RowIndex].StackSize ||
                    rows[lot.RowIndex].Before % rows[lot.RowIndex].StackSize != 0)
                .OrderBy(lot => lot.RankedProfit / (decimal)lot.SlotMovement).FirstOrDefault();
            if (quantityLot.AddedSlots > 0)
            {
                var row = rows[quantityLot.RowIndex];
                int topUp = (row.StackSize - row.Before % row.StackSize) % row.StackSize;
                int oneSlotFewer = topUp + (quantityLot.AddedSlots - 1) * row.StackSize;
                foreach (int units in new[] { oneSlotFewer, topUp }.Distinct().Where(units => units > 0 && units < row.Units))
                    trials.Add(new ContinuationTrial(through, new PurchaseEdit(quantityLot.RowIndex, quantityLot.Destination, units)));
            }

            var earlier = ResaleEdits(bottleneck, rows, input, free, earlier: true)
                .OrderByDescending(edit => edit.Value).FirstOrDefault();
            if (earlier.Value > 0)
            {
                trials.Add(new ContinuationTrial(through, earlier.Edit));
                if (earlier.Edit.RowIndex != omitted.RowIndex)
                    trials.Add(new ContinuationTrial(through, earlier.Edit, omitted));
            }
            var later = ResaleEdits(bottleneck, rows, input, free, earlier: false)
                .OrderByDescending(edit => edit.Value).FirstOrDefault();
            if (later.Value > 0) trials.Add(new ContinuationTrial(through, later.Edit));
        }
        return trials.Distinct().ToArray();
    }

    private static IEnumerable<ResaleEdit> ResaleEdits(IEnumerable<WaitingLot> lots, IReadOnlyList<TradeRow> rows,
        CircuitInput input, int[] free, bool earlier)
    {
        var route = input.Stops;
        foreach (var lot in lots)
        {
            var row = rows[lot.RowIndex];
            int first = earlier ? lot.Origin + 1 : lot.Destination + 1;
            int end = earlier ? lot.Destination : route.Count;
            for (int to = first; to < end; to++)
            {
                var stop = route[to];
                if (!earlier && free[to - 1] < lot.AddedSlots) break;
                if (!stop.Days.HasValue || stop.MarketId == row.MarketId ||
                    !SalePrices(stop).TryGetValue(row.GoodsId, out var quote)) continue;
                long profit = (long)(RankSalePrice(quote, stop, input.MarketStockLifetime) * row.Units) + row.Total;
                if (profit <= 0) continue;
                long difference = profit - lot.RankedProfit;
                long movement = lot.AddedSlots * MovementBetween(route, Math.Min(to, lot.Destination),
                    Math.Max(to, lot.Destination));
                if (earlier)
                    yield return new ResaleEdit(new PurchaseEdit(lot.RowIndex, to, row.Units),
                        movement / (decimal)Math.Max(1L, -difference));
                else if (difference > 0)
                    yield return new ResaleEdit(new PurchaseEdit(lot.RowIndex, to, row.Units),
                        difference / (decimal)movement);
            }
        }
    }
}
