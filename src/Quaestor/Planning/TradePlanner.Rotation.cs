using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private readonly record struct RotationChange(int Row, TradeRow? Replacement, bool NewGood,
        long ExpectedGain, long MovementSaved, long QuoteAllowance);

    /**
        <summary>Tests trade replacements that release cargo capacity for later profitable purchases.</summary>
    */
    private static CircuitState ImproveMidroute(CircuitState incumbent, CircuitInput input, ResaleOption[][][] purchases,
        Func<int, ILookup<int, TradeRow>, CircuitState> replay, CancellationToken cancellation)
    {
        var rows = ReadPlan(incumbent.Last);
        var route = input.Stops;
        var bought = MarketQuantities(rows.Where(row => row.Purchase.HasValue));
        var sold = MarketQuantities(rows.Where(row => row.RankedProceeds.HasValue));
        var visits = rows.ToLookup(row => row.StopIndex);
        var cash = new long[route.Count];
        var fullLegs = new int[route.Count + 1];
        long balance = input.Cash;
        int slots = input.FreeSlots;
        for (int stop = 0; stop < route.Count; stop++)
        {
            foreach (var row in visits[stop])
            {
                balance = row.TotalCash;
                slots = row.FreeMainSlots ?? slots;
            }
            cash[stop] = balance;
            fullLegs[stop + 1] = fullLegs[stop] + (slots <= 0 ? 1 : 0);
        }

        var changes = new List<RotationChange>();
        for (int index = 0; index < rows.Count; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var lot = rows[index];
            if (lot.StopIndex == 0 || lot.Purchase is not { } current || current.ResaleStopIndex <= lot.StopIndex + 1)
                continue;
            int origin = lot.StopIndex;
            int booked = current.ResaleStopIndex;
            if (fullLegs[booked] == fullLegs[origin]) continue;
            var options = purchases[origin].First(group => group[0].Product.Id == lot.GoodsId);
            var original = options.FirstOrDefault(option => option.Destination == booked);
            // Linked resale assignments may have booked a quote beyond the original shortlist.
            if (original.Product.Id == null)
            {
                if (!SalePrices(route[booked]).TryGetValue(lot.GoodsId, out var quote)) continue;
                original = options[0] with
                {
                    Destination = booked,
                    Quote = quote,
                    RankedUnitPrice = RankSalePrice(quote, route[booked], input.MarketStockLifetime)
                };
            }
            long previousMargin = original.RankedMargin(lot.Units);
            long previousDiscount = original.QuoteDiscount(lot.Units);
            int lotSlots = Stacks(lot.Units, lot.StackSize);

            // The replay keeps the other purchases at this stop fixed, so skipping starts earning turnover one stop later.
            AddChange(null, origin, origin + 1, -previousMargin, previousDiscount);
            foreach (var option in options.Where(option => option.Destination < booked && option.RankedMargin(lot.Units) > 0))
            {
                AddChange(ChangeDestination(lot, option.Destination), option.Destination, option.Destination,
                    option.RankedMargin(lot.Units) - previousMargin,
                    Math.Max(previousDiscount, option.QuoteDiscount(lot.Units)));
            }
            foreach (var group in purchases[origin])
            {
                var product = group[0].Product;
                if (product.Id == lot.GoodsId || visits[origin].Any(row => row.Purchase.HasValue && row.GoodsId == product.Id))
                    continue;
                int available = product.ComparisonQuantity - bought.GetValueOrDefault((lot.MarketId, product.Id));
                foreach (var option in group.Where(option => option.Destination < booked))
                {
                    int room = MaxMarketStacks * product.StackSize -
                        sold.GetValueOrDefault((route[option.Destination].MarketId, product.Id));
                    int units = product.AffordableQuantity(Math.Min(available, Math.Min(room, lotSlots * product.StackSize)),
                        cash[origin] - lot.Total);
                    if (units <= 0) continue;
                    long margin = option.RankedMargin(units);
                    if (margin <= 0) continue;
                    var replacement = lot with
                    {
                        GoodsId = product.Id,
                        Units = units,
                        StackSize = product.StackSize,
                        Purchase = current with { Product = product, ResaleStopIndex = option.Destination }
                    };
                    AddChange(replacement, option.Destination, option.Destination, margin - previousMargin,
                        Math.Max(previousDiscount, option.QuoteDiscount(units)));
                }
            }

            void AddChange(TradeRow? replacement, int release, int firstPurchase, long marginalChange, long allowance)
            {
                long gain = marginalChange + EstimateTurnover(firstPurchase, booked, lot, replacement);
                if (gain <= 0) return;
                changes.Add(new RotationChange(index, replacement, replacement.HasValue && replacement.Value.GoodsId != lot.GoodsId,
                    gain, MovementBetween(route, release, booked) * lotSlots, allowance));
            }
        }

        // Separate substitutions from resale changes so a single kind cannot consume both complete replays.
        var ranked = changes.OrderByDescending(change => change.ExpectedGain).ThenByDescending(change => change.MovementSaved);
        var groups = ranked.GroupBy(change => change.NewGood).Select(group => group
            .GroupBy(change => rows[change.Row].StopIndex).Select(stop => stop.First()).Take(3).ToArray()).ToArray();
        var shortlist = new List<RotationChange>();
        if (groups.Length > 1)
        {
            for (int rank = 0; rank < 3; rank++)
                foreach (var group in groups)
                    if (rank < group.Length) shortlist.Add(group[rank]);
        }
        else
            shortlist.AddRange(ranked.GroupBy(change => rows[change.Row].StopIndex).Select(group => group.First()).Take(4));

        var selected = incumbent;
        var evaluated = new HashSet<bool>();
        int attempts = 0;
        int completed = 0;
        foreach (var change in shortlist)
        {
            cancellation.ThrowIfCancellationRequested();
            if (completed == 2 || attempts == 4) break;
            if (groups.Length > 1 && evaluated.Contains(change.NewGood)) continue;
            attempts++;
            int stop = rows[change.Row].StopIndex;
            var prefix = rows.TakeWhile(row => row.StopIndex <= stop).ToList();
            if (change.Replacement is { } updated) prefix[change.Row] = updated;
            else prefix.RemoveAt(change.Row);
            var candidate = replay(stop, prefix.ToLookup(row => row.StopIndex));
            if (candidate == null) continue;
            completed++;
            evaluated.Add(change.NewGood);
            if (!Outranks(candidate, selected)) continue;
            if (candidate.SlotMovement > selected.SlotMovement &&
                candidate.RankedCash - selected.RankedCash <= change.QuoteAllowance) continue;
            selected = candidate;
        }
        return selected;

        long EstimateTurnover(int first, int last, TradeRow removed, TradeRow? replacement)
        {
            var marginAfter = new long[last + 1];
            for (int origin = last - 1; origin >= first; origin--)
            {
                marginAfter[origin] = marginAfter[origin + 1];
                foreach (var group in purchases[origin])
                    foreach (var option in group)
                    {
                        int destination = option.Destination;
                        if (destination > last || fullLegs[destination] == fullLegs[origin]) continue;
                        var product = option.Product;
                        string market = route[origin].MarketId;
                        string outlet = route[destination].MarketId;
                        int available = product.ComparisonQuantity - bought.GetValueOrDefault((market, product.Id));
                        int room = MaxMarketStacks * product.StackSize - sold.GetValueOrDefault((outlet, product.Id));
                        if (product.Id == removed.GoodsId)
                        {
                            if (market == removed.MarketId) available += removed.Units;
                            if (outlet == removed.Purchase.Value.ResaleMarket) room += removed.Units;
                        }
                        if (replacement is { } added && product.Id == added.GoodsId)
                        {
                            if (market == added.MarketId) available -= added.Units;
                            if (outlet == route[added.Purchase.Value.ResaleStopIndex].MarketId) room -= added.Units;
                        }
                        int units = product.AffordableQuantity(Math.Min(product.StackSize, Math.Min(available, room)), cash[origin]);
                        if (units <= 0) continue;
                        long margin = option.RankedMargin(units);
                        if (margin > 0)
                            marginAfter[origin] = Math.Max(marginAfter[origin], margin + marginAfter[destination]);
                    }
            }
            return marginAfter[first];
        }
    }
}
