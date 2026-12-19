using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private readonly record struct DepartureSubstitution(int RowIndex, ResaleOption Option, int Units, long Mobility, long Rank);

    /**
        <summary>Compares alternative goods purchased in the departure market using the completed itinerary outcome.</summary>
    */
    private static List<TradeRow> CompareDepartureProducts(CircuitState incumbent, CircuitInput input,
        ResaleOption[][] purchases, Func<ILookup<int, TradeRow>, CircuitState> replay, CancellationToken cancellation)
    {
        var rows = ReadPlan(incumbent.Last);
        var opening = rows.TakeWhile(row => row.StopIndex == 0).ToArray();
        if (opening.LastOrDefault().FreeMainSlots != 0) return rows;
        var usedProducts = opening.Where(row => row.Purchase.HasValue).Select(row => row.GoodsId).ToHashSet();
        var choices = new List<DepartureSubstitution>();
        for (int i = 0; i < opening.Length; i++)
        {
            var old = opening[i];
            if (old.Purchase is not { } booking) continue;
            foreach (var group in purchases)
            {
                var product = group[0].Product;
                if (usedProducts.Contains(product.Id)) continue;
                int units = Math.Min(product.ComparisonQuantity, Stacks(old.Units, old.StackSize) * product.StackSize);
                foreach (var option in group)
                {
                    if (units <= 0 || option.Destination > booking.ResaleStopIndex || option.RankedMargin(units) <= 0) continue;
                    long gain = option.Margin(units) - booking.Profit;
                    if (gain <= 0 && option.Destination == booking.ResaleStopIndex) continue;
                    long earlier = option.Destination == booking.ResaleStopIndex ? 0 :
                        MovementBetween(input.Stops, option.Destination, booking.ResaleStopIndex);
                    choices.Add(new DepartureSubstitution(i, option, units, earlier, gain));
                }
            }
        }
        var shortlist = choices.OrderByDescending(choice => choice.Rank).ThenByDescending(choice => choice.Mobility)
            .GroupBy(choice => (choice.RowIndex, choice.Option.Product.Id)).Select(group => group.First()).Take(4);
        var best = incumbent;
        int completed = 0;
        foreach (var choice in shortlist)
        {
            cancellation.ThrowIfCancellationRequested();
            var old = rows[choice.RowIndex];
            var product = choice.Option.Product;
            int destination = choice.Option.Destination;
            var schedule = rows.ToArray();
            schedule[choice.RowIndex] = old with
            {
                GoodsId = product.Id,
                Units = choice.Units,
                StackSize = product.StackSize,
                Purchase = old.Purchase.Value with { Product = product, ResaleStopIndex = destination }
            };
            // Replaying the same orders is enough to confirm the released space, funding and resale allowance.
            var result = replay(schedule.ToLookup(row => row.StopIndex));
            if (result == null) continue;
            completed++;
            if (result.SlotMovement <= incumbent.SlotMovement && result.Cash >= incumbent.Cash && Outranks(result, best))
                best = result;
            if (completed == 2) break;
        }
        return best == incumbent ? rows : ReadPlan(best.Last);
    }
}
