using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private const int TurnoverReplayLimit = 8;

    private readonly record struct Turnover(int OpeningIndex, TradeRow? First, TradeRow Second, long Gain, long Saved);

    /**
        <summary>Compares early sales and subsequent reuse of released slots over the remainder of the itinerary.</summary>
    */
    private static List<TradeRow> CompareDepartureTurnover(List<TradeRow> rows, CircuitInput input,
        ResaleOption[][][] purchases, Func<ILookup<int, TradeRow>, CircuitState> replay, CancellationToken cancellation)
    {
        if (rows.Count == 0) return rows;
        var stops = input.Stops;
        var visits = rows.ToLookup(row => row.StopIndex);
        var opening = visits[0].ToArray();
        if (opening.LastOrDefault().FreeMainSlots != 0) return rows;
        var departureGoods = opening.Where(row => row.Purchase.HasValue).Select(row => row.GoodsId).ToHashSet();
        var bought = MarketQuantities(rows.Where(row => row.Purchase.HasValue));
        var sold = MarketQuantities(rows.Where(row => row.RankedProceeds.HasValue));
        var choices = new List<Turnover>();

        for (int openingIndex = 0; openingIndex < opening.Length; openingIndex++)
        {
            cancellation.ThrowIfCancellationRequested();
            var old = opening[openingIndex];
            int? previousFree = openingIndex == 0 ? input.FreeSlots : opening[openingIndex - 1].FreeMainSlots;
            if (old.Purchase is not { } booking || previousFree == null ||
                old.FreeMainSlots != previousFree - 1) continue;
            int booked = booking.ResaleStopIndex;
            if (booked < 2) continue;
            var replacements = new List<(TradeRow? Row, int Release, long Nominal, long Ranked)> { (null, 1, 0, 0) };

            foreach (var group in purchases[0])
            {
                var product = group[0].Product;
                if (departureGoods.Contains(product.Id)) continue;
                foreach (var option in group.Where(option => option.Destination < booked))
                {
                    int units = AvailableUnits(option, 0);
                    if (units <= 0 || option.RankedMargin(units) <= 0) continue;
                    replacements.Add((BuyRow(old, 0, option, units), option.Destination,
                        option.Margin(units), option.RankedMargin(units)));
                }
            }

            var following = new List<(TradeRow Row, long Nominal, long Ranked)>();
            for (int origin = 1; origin < booked; origin++)
                foreach (var group in purchases[origin])
                    foreach (var option in group.Where(option => option.Destination <= booked))
                    {
                        int units = AvailableUnits(option, origin);
                        if (units <= 0 || option.RankedMargin(units) <= 0) continue;
                        following.Add((BuyRow(old, origin, option, units), option.Margin(units), option.RankedMargin(units)));
                    }

            foreach (var first in replacements)
                foreach (var second in following)
                {
                    if (second.Row.StopIndex < first.Release) continue;
                    long gain = first.Ranked + second.Ranked - booking.RankedProfit.GetValueOrDefault(booking.Profit);
                    if (gain <= 0 || first.Nominal + second.Nominal < booking.Profit) continue;
                    long occupied = MovementBetween(stops, second.Row.StopIndex, second.Row.Purchase.Value.ResaleStopIndex);
                    if (first.Row is { } initial) occupied += MovementBetween(stops, 0, initial.Purchase.Value.ResaleStopIndex);
                    long saved = MovementBetween(stops, 0, booked) - occupied;
                    if (saved < 0) continue;
                    choices.Add(new Turnover(openingIndex, first.Row, second.Row, gain, saved));
                }
        }

        if (choices.Count == 0) return rows;

        long baselineCash = rows.Last().TotalCash;
        long baselineRank = baselineCash - rows.Sum(row => row.RankedProceeds.HasValue ? row.Total - row.RankedProceeds.Value : 0);
        long baselineMovement = 0;
        int free = input.FreeSlots;
        long slots = input.Cargo.Sum(lot => (long)lot.OccupiedMainSlots) + free;
        for (int i = 0; i + 1 < stops.Count; i++)
        {
            foreach (var row in visits[i]) free = row.FreeMainSlots ?? free;
            baselineMovement += (slots - free) * MovementBetween(stops, i, i + 1);
        }

        // Replay both trades with the unchanged orders against the shared stock and capacity.
        CircuitState best = null;
        foreach (var choice in choices.OrderByDescending(c => c.Gain).ThenByDescending(c => c.Saved).Take(TurnoverReplayLimit))
        {
            cancellation.ThrowIfCancellationRequested();
            var schedule = rows.ToList();
            if (choice.First is { } first) schedule[choice.OpeningIndex] = first;
            else schedule.RemoveAt(choice.OpeningIndex);
            schedule.Add(choice.Second);
            var candidate = replay(schedule.ToLookup(row => row.StopIndex));
            if (candidate == null || candidate.Cash < baselineCash || candidate.RankedCash <= baselineRank ||
                candidate.SlotMovement > baselineMovement) continue;
            if (best == null || Outranks(candidate, best)) best = candidate;
        }
        return best == null ? rows : ReadPlan(best.Last);

        int AvailableUnits(ResaleOption option, int origin)
        {
            var product = option.Product;
            int remaining = product.ComparisonQuantity - bought.GetValueOrDefault((stops[origin].MarketId, product.Id));
            int saleRoom = MaxMarketStacks * product.StackSize -
                sold.GetValueOrDefault((stops[option.Destination].MarketId, product.Id));
            return Math.Min(product.StackSize, Math.Min(remaining, saleRoom));
        }

        TradeRow BuyRow(TradeRow template, int origin, ResaleOption option, int units) =>
            template with
            {
                StopIndex = origin,
                MarketId = stops[origin].MarketId,
                GoodsId = option.Product.Id,
                Units = units,
                StackSize = option.Product.StackSize,
                Purchase = template.Purchase.Value with
                { Product = option.Product, ResaleStopIndex = option.Destination }
            };
    }
}
