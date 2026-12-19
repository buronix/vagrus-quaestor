using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private const int MultiSlotReplayLimit = 24;
    private const int ReplaysPerDepartureLot = 8;
    private const int FollowOnOffersPerStop = 4;

    private readonly record struct ReuseTrade(TradeRow Order, long Nominal, long Ranked);
    private readonly record struct SlotReuse(int RowIndex, TradeRow Opening, TradeRow First, TradeRow? Second, long Gain, long Saved);

    /**
        <summary>Tests a group of released slots against coordinated follow-up trade opportunities.</summary>
    */
    private static List<TradeRow> CompareMultiSlotTurnover(List<TradeRow> rows, CircuitInput input, ResaleOption[][][] purchases,
        Func<ILookup<int, TradeRow>, CircuitState> replay, CancellationToken cancellation)
    {
        if (rows.Count == 0) return rows;
        var stops = input.Stops;
        var visits = rows.ToLookup(row => row.StopIndex);
        var departure = visits[0].ToArray();
        if (departure.LastOrDefault().FreeMainSlots != 0) return rows;

        var reduced = new List<(int Index, TradeRow Row, int Booked, int Slots, int Units)>();
        for (int i = 0; i < departure.Length; i++)
        {
            var row = departure[i];
            if (row.Purchase is not { } booking || booking.ResaleStopIndex < 2) continue;
            int occupied = (i == 0 ? input.FreeSlots : departure[i - 1].FreeMainSlots.GetValueOrDefault(input.FreeSlots)) -
                row.FreeMainSlots.GetValueOrDefault(input.FreeSlots);
            if (occupied < 2) continue;
            var startingCargo = input.Cargo.FirstOrDefault(lot => lot.GoodsId == row.GoodsId);
            // Departure trades and mission actions only change cargo in the main hold.
            int outsideMain = Math.Max(0, startingCargo.Units - startingCargo.MainUnits);
            int carried = Math.Max(0, row.Before - outsideMain);
            int oneSlotLess = Math.Max(0, (Stacks(carried + row.Units, row.StackSize) - 1) * row.StackSize - carried);
            reduced.Add((i, row, booking.ResaleStopIndex, occupied, oneSlotLess));
        }
        if (reduced.Count == 0) return rows;

        var bought = MarketQuantities(rows.Where(row => row.Purchase.HasValue));
        var sold = MarketQuantities(rows.Where(row => row.RankedProceeds.HasValue));
        var choices = new List<SlotReuse>();
        foreach (var old in reduced)
        {
            cancellation.ThrowIfCancellationRequested();
            var booking = old.Row.Purchase.Value;
            var options = purchases[0].First(group => group[0].Product.Id == old.Row.GoodsId);
            int last = old.Booked;
            var offers = new List<ReuseTrade>();
            for (int origin = 1; origin < last; origin++)
                foreach (var group in purchases[origin])
                    foreach (var option in group)
                    {
                        if (option.Destination > last) continue;
                        var product = option.Product;
                        if (bought.ContainsKey((stops[origin].MarketId, product.Id))) continue;
                        int available = MaxMarketStacks * product.StackSize -
                            sold.GetValueOrDefault((stops[option.Destination].MarketId, product.Id));
                        int units = Math.Min(available, product.UnitsForOneSlot);
                        if (units <= 0 || option.RankedMargin(units) <= 0) continue;
                        offers.Add(new ReuseTrade(CreateOrder(old.Row, origin, option, units),
                            option.Margin(units), option.RankedMargin(units)));
                    }

            // Compare trimming to the previous slot boundary and selling the original quantity earlier.
            var changes = new List<(TradeRow Row, int Release, long Nominal, long Ranked, long Saved)>();
            if (old.Units > 0 && old.Units < old.Row.Units &&
                SalePrices(stops[last]).TryGetValue(old.Row.GoodsId, out var quote))
            {
                var option = options[0] with
                {
                    Destination = last,
                    Quote = quote,
                    RankedUnitPrice = RankSalePrice(quote, stops[last], input.MarketStockLifetime)
                };
                if (option.RankedMargin(old.Units) > 0)
                    changes.Add((CreateOrder(old.Row, 0, option, old.Units), 1, option.Margin(old.Units),
                        option.RankedMargin(old.Units), MovementBetween(stops, 0, last)));
            }
            foreach (var option in options.Where(option => option.Destination < last))
                if (option.RankedMargin(old.Row.Units) > 0)
                    changes.Add((CreateOrder(old.Row, 0, option, old.Row.Units), option.Destination,
                        option.Margin(old.Row.Units), option.RankedMargin(old.Row.Units),
                        old.Slots * MovementBetween(stops, option.Destination, last)));

            var bestAfter = offers.GroupBy(offer => offer.Order.StopIndex).ToDictionary(group => group.Key, group =>
                group.OrderByDescending(offer => offer.Ranked).Take(FollowOnOffersPerStop).ToArray());
            foreach (var change in changes)
                foreach (var first in offers.Where(offer => offer.Order.StopIndex >= change.Release))
                {
                    long firstMovement = MovementBetween(stops, first.Order.StopIndex, first.Order.Purchase.Value.ResaleStopIndex);
                    AddChoice(null, 0, 0, 0);
                    for (int next = first.Order.Purchase.Value.ResaleStopIndex; next < last; next++)
                    {
                        if (!bestAfter.TryGetValue(next, out var nextOffers)) continue;
                        foreach (var second in nextOffers)
                            AddChoice(second.Order, second.Nominal, second.Ranked,
                                MovementBetween(stops, next, second.Order.Purchase.Value.ResaleStopIndex));
                    }

                    void AddChoice(TradeRow? second, long nominal, long ranked, long movement)
                    {
                        long gain = change.Ranked + first.Ranked + ranked - booking.RankedProfit.GetValueOrDefault(booking.Profit);
                        long saved = change.Saved - firstMovement - movement;
                        if (gain <= 0 || saved < 0 || change.Nominal + first.Nominal + nominal < booking.Profit) return;
                        choices.Add(new SlotReuse(old.Index, change.Row, first.Order, second, gain, saved));
                    }
                }
        }

        if (choices.Count == 0) return rows;
        var baseline = replay(rows.ToLookup(row => row.StopIndex));
        if (baseline == null) return rows;
        CircuitState best = baseline;
        // Reserve trials for each edited lot and quantity so crowded offers cannot consume all full replays.
        var shortlist = new List<SlotReuse>();
        foreach (var group in choices.GroupBy(choice => (choice.RowIndex, choice.Opening.Units)))
            shortlist.AddRange(group.OrderByDescending(choice => choice.Gain).ThenByDescending(choice => choice.Saved)
                .Take(ReplaysPerDepartureLot));
        foreach (var choice in shortlist.OrderByDescending(choice => choice.Gain).ThenByDescending(choice => choice.Saved)
                     .Take(MultiSlotReplayLimit))
        {
            cancellation.ThrowIfCancellationRequested();
            var schedule = rows.ToList();
            schedule[choice.RowIndex] = choice.Opening;
            schedule.Add(choice.First);
            if (choice.Second is { } second) schedule.Add(second);
            var candidate = replay(schedule.ToLookup(row => row.StopIndex));
            if (candidate == null || candidate.Cash < baseline.Cash || candidate.SlotMovement > baseline.SlotMovement ||
                !Outranks(candidate, best)) continue;
            best = candidate;
        }
        return best == baseline ? rows : ReadPlan(best.Last);

        TradeRow CreateOrder(TradeRow template, int origin, ResaleOption option, int units) =>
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
