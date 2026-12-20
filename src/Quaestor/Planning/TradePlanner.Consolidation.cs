using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    /**
        <summary>Eliminates opposing commercial orders at one visit by retaining cargo and replaying the complete itinerary.</summary>
    */
    private static List<TradeRow> ConsolidateSameVisitTrades(List<TradeRow> rows, CircuitInput input, long mainSlots,
        Func<ILookup<int, TradeRow>, CircuitState> replay, CancellationToken cancellation)
    {
        var supplyGoods = SupplyGoods(input);
        CircuitState original = null;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            CircuitState improved = null;
            var sales = rows.Select((row, index) => (Row: row, Index: index))
                .Where(item => item.Row.RankedProceeds.HasValue && !item.Row.SupplyPrerequisite)
                .ToLookup(item => (item.Row.StopIndex, item.Row.GoodsId));
            for (int buyIndex = 0; buyIndex < rows.Count && improved == null; buyIndex++)
            {
                var buy = rows[buyIndex];
                if (!buy.Purchase.HasValue) continue;
                foreach (var sale in sales[(buy.StopIndex, buy.GoodsId)])
                {
                    cancellation.ThrowIfCancellationRequested();
                    var edited = RetainInsteadOfTrading(rows, buyIndex, sale.Index, input.Stops);
                    if (edited == null) continue;
                    original ??= ReplayComparablePlan(rows, input, mainSlots, (_, schedule) => replay(schedule));
                    if (original == null) return rows;
                    var candidate = replay(edited.Where(row => row.Units > 0 || row.Accept.HasValue)
                        .Where(IsScheduledOrder).ToLookup(row => row.StopIndex));
                    if (candidate == null || candidate.Cash < original.Cash || candidate.RankedCash < original.RankedCash ||
                        candidate.SlotMovement > original.SlotMovement || !SameEndingCargo(original, candidate, supplyGoods)) continue;
                    improved = candidate;
                    break;
                }
            }
            if (improved == null) return rows;
            original = improved;
            rows = ReadPlanRows(improved);
        }
    }

    /**
        <summary>Reduces both orders by their shared units and directs the retained goods to the planned resale.</summary>
    */
    private static List<TradeRow> RetainInsteadOfTrading(IReadOnlyList<TradeRow> rows, int buyIndex, int saleIndex,
        IReadOnlyList<Stop> stops)
    {
        var buy = rows[buyIndex];
        var sale = rows[saleIndex];
        int units = Math.Min(buy.Units, sale.Units);
        int destination = buy.Purchase.Value.ResaleStopIndex;
        if (units <= 0 || destination <= buy.StopIndex || destination >= stops.Count) return null;
        var edited = rows.ToList();
        edited[buyIndex] = buy with { Units = buy.Units - units };
        if (IsCarriedSale(sale))
        {
            edited[saleIndex] = sale with { Units = sale.Units - units };
            int existing = edited.FindIndex(row => row.StopIndex == destination && row.GoodsId == buy.GoodsId && IsCarriedSale(row));
            if (existing >= 0)
                edited[existing] = edited[existing] with { Units = edited[existing].Units + units };
            else
                edited.Insert(0, sale with { StopIndex = destination, MarketId = stops[destination].MarketId, Units = units });
        }
        else
        {
            // A previously purchased shipment is sold automatically by replay. Retarget its retained portion at its origin.
            int origin = edited.FindIndex(row => row.Purchase is { } purchase && row.GoodsId == sale.GoodsId &&
                row.MarketId == sale.PurchaseMarket && purchase.ResaleStopIndex == sale.StopIndex && row.Units == sale.Units);
            if (origin < 0) return null;
            var shipment = edited[origin];
            edited[origin] = shipment with { Units = shipment.Units - units };
            edited.Insert(origin + 1, EditPurchase(shipment, new PurchaseEdit(origin, destination, units), stops));
        }
        return edited;
    }
}
