using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private const int CargoReuseTrials = 6;

    private readonly record struct CargoSwap(int PurchaseIndex, int SaleIndex, long Saving);

    /**
        <summary>Tests retaining existing cargo in place of a more expensive purchase of the same quantity.</summary>
        <returns>A verified replacement plan, or null when no substitution improves the circuit.</returns>
    */
    private static CircuitState CompareCarriedCargoReuse(IReadOnlyList<TradeRow> rows, CircuitState replayedWinner,
        CircuitInput input, long mainSlots, Func<int, ILookup<int, TradeRow>, CircuitState> replay,
        CancellationToken cancellation)
    {
        var swaps = FindCargoSwaps(rows).OrderByDescending(swap => swap.Saving).Take(CargoReuseTrials).ToArray();
        if (swaps.Length == 0) return null;

        var original = replayedWinner ?? ReplayComparablePlan(rows, input, mainSlots, replay);
        if (original == null) return null;
        var supplyGoods = SupplyGoods(input);
        int lastStop = input.Stops.Count - 1;
        var best = original;
        foreach (var swap in swaps)
        {
            cancellation.ThrowIfCancellationRequested();
            var purchase = rows[swap.PurchaseIndex];
            int destination = purchase.Purchase.Value.ResaleStopIndex;
            var schedule = rows.Where((row, index) => index != swap.PurchaseIndex && index != swap.SaleIndex &&
                IsScheduledOrder(row)).ToList();
            int saleAtDestination = schedule.FindIndex(row => row.StopIndex == destination &&
                row.GoodsId == purchase.GoodsId && IsCarriedSale(row));
            if (saleAtDestination >= 0)
            {
                var existing = schedule[saleAtDestination];
                schedule[saleAtDestination] = existing with { Units = existing.Units + purchase.Units };
            }
            else
            {
                var stop = input.Stops[destination];
                // Booked shipments are delivered first by the ledger, then run this retained-cargo sale.
                schedule.Insert(0, rows[swap.SaleIndex] with { StopIndex = destination, MarketId = stop.MarketId });
            }
            var candidate = replay(lastStop, schedule.ToLookup(row => row.StopIndex));
            if (candidate == null || candidate.Cash <= original.Cash || candidate.SlotMovement > original.SlotMovement ||
                !Outranks(candidate, best) || !SameEndingCargo(original, candidate, supplyGoods)) continue;
            best = candidate;
        }
        return best == original ? null : best;
    }

    private static IEnumerable<CargoSwap> FindCargoSwaps(IReadOnlyList<TradeRow> rows)
    {
        var carriedSales = rows.Select((row, index) => (Row: row, Index: index))
            .Where(item => IsCarriedSale(item.Row)).ToLookup(item => (item.Row.GoodsId, item.Row.Units));
        for (int index = 0; index < rows.Count; index++)
        {
            var purchase = rows[index];
            if (purchase.Purchase is not { } booking) continue;
            foreach (var sale in carriedSales[(purchase.GoodsId, purchase.Units)])
            {
                if (sale.Row.StopIndex < purchase.StopIndex || sale.Row.StopIndex >= booking.ResaleStopIndex) continue;
                long saving = -(long)purchase.Total - sale.Row.Total;
                if (saving > 0) yield return new CargoSwap(index, sale.Index, saving);
            }
        }
    }
}
