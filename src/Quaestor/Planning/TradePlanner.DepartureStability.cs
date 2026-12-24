using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    /**
        <summary>Compares a departure purchase that expands existing cargo against keeping its current slots.</summary>
        <remarks>Only the most exposed local order is reconsidered, and only if a later leg runs out of space.</remarks>
    */
    private static List<TradeRow> ReviewDeparturePurchase(List<TradeRow> rows, CircuitInput input, long mainSlots,
        Func<int, ILookup<int, TradeRow>, CircuitState> replay,
        Func<CircuitState, int, CircuitState> search, CancellationToken cancellation)
    {
        if (input.Stops[0].LivePrices == null || input.Stops[0].Stock == null) return rows;
        var (_, freeByStop) = MeasurePurchaseOccupancy(rows, input);
        var order = rows.TakeWhile(row => row.StopIndex == 0)
            .Where(row => row.Purchase is { RankedProfit: > 0 } purchase && row.Before > 0 && row.StackSize > 0 &&
                Stacks(row.After, row.StackSize) > Stacks(row.Before, row.StackSize) &&
                Array.IndexOf(freeByStop, 0, 0, purchase.ResaleStopIndex) >= 0 &&
                rows.Any(sale => sale.GoodsId == row.GoodsId && IsCarriedSale(sale) &&
                    sale.StopIndex > 0 && sale.StopIndex < purchase.ResaleStopIndex))
            .OrderBy(row => row.Purchase.Value.RankedProfit.Value /
                (decimal)((Stacks(row.After, row.StackSize) - Stacks(row.Before, row.StackSize)) *
                    MovementBetween(input.Stops, 0, row.Purchase.Value.ResaleStopIndex)))
            .FirstOrDefault();
        if (order.Purchase == null) return rows;

        // One restricted search considers both buying nothing and filling a partial stack. It may
        // choose a different initial sale, so replaying only the old departure orders would miss it.
        int room = (order.StackSize - order.Before % order.StackSize) % order.StackSize;
        var stops = input.Stops.ToArray();
        var stock = stops[0].Stock.ToDictionary(item => item.Key, item => item.Value);
        var product = stock[order.GoodsId];
        stock[order.GoodsId] = product with { Stock = Math.Min(product.Stock, room), BuyQuantity = Math.Min(product.BuyQuantity, room) };
        stops[0] = stops[0] with { Stock = stock };
        var restricted = new CircuitInput(input.Cargo, stops, input.FreeSlots, input.Cash, input.Contracts,
            input.Offers, input.Day, input.Provisions, input.MarketStockLifetime, input.DeparturePurchases, input.DepartureSalePrices);
        var proposed = SlotReuseSearch.PlanCircuit(restricted, cancellation);
        var alternative = ReadPlanRows(proposed);
        var reviewed = ReviewWinningPlan(alternative, proposed, restricted, mainSlots, replay, search, cancellation);
        if (reviewed != null) alternative = ReadPlanRows(reviewed);
        if (EndingRankedCash(alternative, input.Cash) <= EndingRankedCash(rows, input.Cash)) return rows;

        // Validate against the original stock rather than exposing the temporary comparison limit.
        int lastStop = input.Stops.Count - 1;
        var original = replay(lastStop, rows.Where(IsScheduledOrder).ToLookup(row => row.StopIndex));
        var candidate = replay(lastStop, alternative.Where(IsScheduledOrder).ToLookup(row => row.StopIndex));
        if (original == null || candidate == null || !Outranks(candidate, original) || candidate.Cash < original.Cash ||
            candidate.SlotMovement > original.SlotMovement || !SameEndingCargo(original, candidate, SupplyGoods(input))) return rows;
        return ReadPlanRows(candidate);
    }
}
