using System;
using System.Collections.Generic;
using System.Linq;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    /**
        <summary>Applies an altered stop schedule against the shared cargo, cash and market ledger.</summary>
        <returns>The resulting managed state, or null if an order cannot be fulfilled.</returns>
    */
    private static CircuitState ReplayStop(CircuitInput input, CircuitState state, int index, IEnumerable<TradeRow> schedule,
        IEnumerable<TradeRow> mandatory, ResaleOption[][] purchases, long mainSlots, bool exactSales = false)
    {
        var stops = input.Stops;
        var stop = stops[index];
        foreach (var row in mandatory) ApplyMandatory(state, row);
        DeliverShipments(state, stop, index, input.Day);

        foreach (var row in schedule)
        {
            CircuitState next;
            if (IsCarriedSale(row))
            {
                if (!SalePrices(stop).TryGetValue(row.GoodsId, out var quote)) return null;
                decimal rankedUnitPrice = RankSalePrice(quote, stop, input.MarketStockLifetime);
                next = SaleChoices(state, stop, index, row.GoodsId, quote, rankedUnitPrice, exactSales ? row.Units : null)
                    .FirstOrDefault(choice => choice != state && choice.Last.Row.Units == row.Units);
            }
            else if (row.Accept is { } acceptance)
            {
                int destination = FindStop(stops, acceptance.Destination, index + 1);
                var offer = input.Offers.FirstOrDefault(item =>
                    item.Instance == acceptance.Instance && item.FactionId == acceptance.FactionId);
                if (destination < 0 || offer.Cargo == null) return null;
                next = MissionChoices(state, stop, offer, destination).FirstOrDefault(choice => choice != state);
            }
            else if (row.Purchase is { } purchase)
            {
                int destination = purchase.ResaleStopIndex;
                if (destination <= index || destination >= stops.Count) return null;
                var target = stops[destination];
                var options = purchases.FirstOrDefault(group => group[0].Product.Id == row.GoodsId);
                if (options == null || target.MarketId == stop.MarketId || target.Days == null ||
                    !SalePrices(target).TryGetValue(row.GoodsId, out var quote)) return null;
                var resale = options[0] with
                {
                    Destination = destination,
                    Quote = quote,
                    RankedUnitPrice = RankSalePrice(quote, target, input.MarketStockLifetime)
                };
                next = PurchaseChoices(state, stops, index, new[] { resale }, required: true, fixedUnits: row.Units).FirstOrDefault();
            }
            else
                continue;

            if (next == null) return null;
            state = next;
        }
        if (index + 1 < stops.Count)
            state.SlotMovement += Math.Max(0, mainSlots - state.FreeSlots) * MovementBetween(stops, index, index + 1);
        return state;
    }
}
