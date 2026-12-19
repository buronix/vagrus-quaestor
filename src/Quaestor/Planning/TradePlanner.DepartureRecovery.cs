using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    /**
        <summary>Reconsiders a profitable departure purchase by freeing or resizing conflicting planned purchases.</summary>
    */
    private static CircuitState RecoverDeparturePurchase(CircuitState incumbent, CircuitInput input, ResaleOption[][] local,
        Func<int, ILookup<int, TradeRow>, CircuitState> replay, Func<int, CircuitState, CircuitState> search,
        CancellationToken cancellation)
    {
        var rows = ReadPlan(incumbent.Last);
        int firstPurchase = rows.FindIndex(row => row.Purchase.HasValue);
        if (firstPurchase < 0) return incumbent;
        int firstMarket = rows[firstPurchase].StopIndex;
        var departure = rows.TakeWhile(row => row.StopIndex == 0).LastOrDefault();
        if ((departure.FreeMainSlots ?? input.FreeSlots) <= 0) return incumbent;

        long cash = departure.FreeMainSlots.HasValue ? departure.TotalCash : input.Cash;
        ResaleOption[] chosenGood = null;
        ResaleOption bestOutlet = default;
        int units = 0;
        long bestMargin = 0;
        foreach (var group in local)
        {
            cancellation.ThrowIfCancellationRequested();
            var good = group[0].Product;
            int quantity = good.AffordableQuantity(good.UnitsForOneSlot, cash);
            if (quantity == 0) continue;
            foreach (var option in group)
            {
                if (option.Destination <= firstMarket) continue;
                long margin = option.RankedMargin(quantity);
                if (margin <= bestMargin) continue;
                chosenGood = group;
                bestOutlet = option;
                units = quantity;
                bestMargin = margin;
            }
        }
        if (chosenGood == null) return incumbent;

        long allowance = bestOutlet.QuoteDiscount(units);
        var outlet = chosenGood
            .Where(option => option.Destination > firstMarket && option.Destination < bestOutlet.Destination &&
                option.RankedMargin(units) > 0 && bestMargin - option.RankedMargin(units) <= allowance)
            .OrderByDescending(option => option.RankedMargin(units)).FirstOrDefault();
        if (outlet.Product.Id == null) outlet = bestOutlet;

        // Keep the first future market's orders so the optional purchase competes for the same cargo space.
        var product = outlet.Product;
        var purchase = new TradePurchase(product, input.Stops[outlet.Destination].MarketId, 0, false,
            ResaleStopIndex: outlet.Destination);
        var opening = rows.TakeWhile(row => row.StopIndex <= firstMarket).ToList();
        int insertion = opening.FindIndex(row => row.StopIndex != 0);
        opening.Insert(insertion, new TradeRow(product.Id, input.Stops[0].MarketId, 0, units, product.StackSize,
            0, 0, 0, 0, 0, null, Purchase: purchase));

        cancellation.ThrowIfCancellationRequested();
        var prefix = replay(firstMarket, opening.ToLookup(row => row.StopIndex));
        if (prefix == null && TrimPurchaseSlot(opening, firstMarket))
            prefix = replay(firstMarket, opening.ToLookup(row => row.StopIndex));
        if (prefix == null) return incumbent;

        bool Improves(CircuitState candidate) => candidate != null && candidate.Cash >= incumbent.Cash &&
            candidate.SlotMovement <= incumbent.SlotMovement && Outranks(candidate, incumbent);
        var candidate = search(firstMarket, prefix);
        if (Improves(candidate)) return candidate;

        // A second market can still need that slot. Retry with its planned orders and one smaller lot.
        int followingMarket = firstMarket + 1;
        if (outlet.Destination > followingMarket)
        {
            var following = rows.Where(row => row.StopIndex == followingMarket).ToArray();
            if (following.LastOrDefault().FreeMainSlots == 0 && following.Any(row => row.Purchase.HasValue))
            {
                opening.AddRange(following);
                var extended = replay(followingMarket, opening.ToLookup(row => row.StopIndex));
                if (extended == null && TrimPurchaseSlot(opening, followingMarket))
                    extended = replay(followingMarket, opening.ToLookup(row => row.StopIndex));
                if (extended != null)
                {
                    candidate = search(followingMarket, extended);
                    if (Improves(candidate)) return candidate;
                }
            }
        }

        return incumbent;
    }

    private static bool TrimPurchaseSlot(List<TradeRow> rows, int market)
    {
        int index = rows.FindLastIndex(row => row.StopIndex == market && row.Purchase.HasValue && row.StackSize > 0);
        if (index < 0) return false;
        var lot = rows[index];
        // An 11-unit purchase with a stack size of 10 only has to lose one unit.
        int previousCapacity = (Stacks(lot.After, lot.StackSize) - 1) * lot.StackSize;
        int reduced = Math.Max(0, previousCapacity - lot.Before);
        if (reduced == lot.Units) return false;
        if (reduced > 0) rows[index] = lot with { Units = reduced };
        else rows.RemoveAt(index);
        return true;
    }
}
