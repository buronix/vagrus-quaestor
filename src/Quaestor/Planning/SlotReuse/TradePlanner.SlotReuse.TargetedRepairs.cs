using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private static partial class SlotReuseSearch
    {
        private static readonly bool CompareIntermediateResales = true;
        private static readonly bool CompareSelectiveQuantities = true;

        private const int TargetedReplayLimit = 8;
        private readonly record struct TargetedOrder(int Index, TradeRow Replacement, TradeRow? Extra, long Gain);

        /**
            <summary>Tests targeted changes to specific planned trades against the complete shared ledger.</summary>
        */
        private static CircuitState CompareTargetedTrades(CircuitState incumbent, CircuitInput input, ResaleOption[][][] purchases,
            Func<ILookup<int, TradeRow>, CircuitState> replay, CancellationToken cancellation)
        {
            var route = input.Stops;
            var rows = ReadPlanRows(incumbent);
            var sold = Quantities(rows.Where(row => row.RankedProceeds.HasValue));
            var bought = Quantities(rows.Where(row => row.Purchase.HasValue));
            var loads = input.Cargo.ToDictionary(lot => lot.GoodsId);
            var resaleChanges = new List<TargetedOrder>();
            var quantityChanges = new List<TargetedOrder>();
            var best = incumbent;

            for (int index = 0; index < rows.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var row = rows[index];
                if (row.Purchase is not { } booking) continue;
                int origin = row.StopIndex;
                int planned = booking.ResaleStopIndex;
                var options = purchases[origin].FirstOrDefault(group => group[0].Product.Id == row.GoodsId);
                if (options == null) continue;
                var product = booking.Product;
                long oldMargin = booking.RankedProfit ?? booking.Profit;
                var initial = loads.GetValueOrDefault(row.GoodsId);
                int mainBefore = Math.Max(0, row.Before - (initial.Units - initial.MainUnits));
                int heldSlots = Stacks(mainBefore, product.StackSize);
                int slotsAfter = Stacks(mainBefore + row.Units, product.StackSize);

                if (CompareSelectiveQuantities)
                {
                    var oldOutlet = options.FirstOrDefault(option => option.Destination == planned);
                    if (oldOutlet.Product.Id != null)
                    {
                        int available = product.ComparisonQuantity - bought.GetValueOrDefault((row.MarketId, row.GoodsId)) + row.Units;
                        int room = SaleRoom(product, planned) + row.Units;
                        long cash = index == 0 ? input.Cash : rows[index - 1].TotalCash;
                        int maximum = product.AffordableQuantity(Math.Min(available, Math.Min(room, slotsAfter * product.StackSize - mainBefore)), cash);
                        int partial = heldSlots * product.StackSize - mainBefore;
                        int quantity = new[] { partial, partial + product.StackSize }
                            .Where(units => units > 0 && units <= maximum)
                            .OrderByDescending(oldOutlet.RankedMargin).FirstOrDefault();
                        if (product.LotPrices != null)
                        {
                            int free = row.FreeMainSlots ?? 0;
                            int physical = (slotsAfter + free) * product.StackSize - mainBefore;
                            int affordable = product.AffordableQuantity(Math.Min(available, Math.Min(room, physical)), cash);
                            int priced = Math.Min(affordable, product.LotPrices.Length - 1);
                            for (int units = 1; units <= priced; units++)
                                if (units != row.Units && oldOutlet.RankedMargin(units) > oldOutlet.RankedMargin(quantity))
                                    quantity = units;
                        }
                        if (quantity > 0 && oldOutlet.RankedMargin(quantity) > oldMargin &&
                            oldOutlet.Margin(quantity) >= booking.Profit)
                            quantityChanges.Add(new TargetedOrder(index, row with { Units = quantity },
                                null, oldOutlet.RankedMargin(quantity) - oldMargin));
                    }
                }

                if (!CompareIntermediateResales || slotsAfter - heldSlots != 1) continue;
                for (int destination = origin + 1; destination + 1 < route.Count; destination++)
                {
                    var stop = route[destination];
                    if (destination == planned || stop.Days == null || stop.MarketId == row.MarketId ||
                        options.Any(option => option.Destination == destination) ||
                        !SalePrices(stop).TryGetValue(row.GoodsId, out var quote)) continue;

                    int existingUnits = stop.MarketId == route[planned].MarketId ? row.Units : 0;
                    if (SaleRoom(product, destination) + existingUnits < row.Units) continue;
                    var outlet = options[0] with
                    {
                        Destination = destination,
                        Quote = quote,
                        RankedUnitPrice = RankSalePrice(quote, stop, input.MarketStockLifetime)
                    };
                    if (outlet.RankedMargin(row.Units) <= 0 || outlet.Margin(row.Units) <= 0) continue;

                    var redirect = MakeOrder(origin, outlet, row.Units);
                    long gain = outlet.RankedMargin(row.Units) - oldMargin;
                    // Widen the sale menu only when the release can serve a specific next purchase.
                    if (gain > 0 && bookedFollowOn(destination))
                        resaleChanges.Add(new TargetedOrder(index, redirect, null, gain));

                    if (destination >= planned) continue;
                    var followOn = new List<(int From, ResaleOption Option, int Units)>();
                    for (int from = destination; from < planned; from++)
                        foreach (var group in purchases[from])
                            foreach (var option in group)
                            {
                                if (bought.ContainsKey((route[from].MarketId, option.Product.Id))) continue;
                                int units = Math.Min(option.Product.UnitsForOneSlot, SaleRoom(option.Product, option.Destination));
                                if (units > 0 && option.RankedMargin(units) > 0 && option.Margin(units) > 0)
                                    followOn.Add((from, option, units));
                            }
                    foreach (var next in followOn.OrderByDescending(item => (decimal)item.Option.RankedMargin(item.Units) /
                        MovementBetween(route, item.From, item.Option.Destination)).Take(2))
                    {
                        long pairedGain = gain + next.Option.RankedMargin(next.Units);
                        if (pairedGain > 0)
                            resaleChanges.Add(new TargetedOrder(index, redirect, MakeOrder(next.From, next.Option, next.Units), pairedGain));
                    }
                }

                bool bookedFollowOn(int release) => rows.Any(candidate =>
                    candidate.Purchase.HasValue && candidate.StopIndex >= release && candidate.StopIndex > origin &&
                    candidate.GoodsId != row.GoodsId && candidate.StopIndex <= Math.Max(planned, release) + 2);
            }

            var resaleWinner = Test(resaleChanges);
            var quantityWinner = Test(quantityChanges);
            if (resaleWinner is { } resale && quantityWinner is { } resized && resale.Index != resized.Index)
                Try(new[] { resale, resized });
            return best;

            TargetedOrder? Test(List<TargetedOrder> choices)
            {
                TargetedOrder? winner = null;
                long score = incumbent.RankedCash;
                var shortlist = new List<TargetedOrder>();
                foreach (var group in choices.GroupBy(choice => choice.Index))
                    shortlist.AddRange(group.OrderByDescending(choice => choice.Gain).Take(2));
                foreach (var choice in shortlist.OrderByDescending(choice => choice.Gain).Take(TargetedReplayLimit))
                {
                    var candidate = Try(new[] { choice });
                    if (candidate == null || candidate.RankedCash <= score) continue;
                    winner = choice;
                    score = candidate.RankedCash;
                }
                return winner;
            }

            CircuitState Try(TargetedOrder[] edits)
            {
                cancellation.ThrowIfCancellationRequested();
                var schedule = new List<TradeRow>(rows);
                foreach (var edit in edits)
                {
                    schedule[edit.Index] = edit.Replacement;
                    if (edit.Extra is { } extra) schedule.Add(extra);
                }

                var candidate = replay(schedule.ToLookup(row => row.StopIndex));
                if (candidate == null || candidate.Cash < incumbent.Cash || candidate.RankedCash <= incumbent.RankedCash ||
                    !OrderKeys(schedule).SequenceEqual(OrderKeys(ReadPlanRows(candidate)))) return null;
                if (candidate.RankedCash > best.RankedCash) best = candidate;
                return candidate;
            }

            int SaleRoom(MarketBrowse.Product good, int destination) => MaxMarketStacks * good.StackSize -
                sold.GetValueOrDefault((route[destination].MarketId, good.Id));

            TradeRow MakeOrder(int origin, ResaleOption option, int units)
            {
                var good = option.Product;
                var buy = new TradePurchase(good, route[option.Destination].MarketId, option.Margin(units), false,
                    RankedProfit: option.RankedMargin(units), ResaleStopIndex: option.Destination);
                return new TradeRow(good.Id, route[origin].MarketId, origin, units, good.StackSize,
                    0, 0, 0, 0, 0, null, Purchase: buy);
            }
        }
    }
}
