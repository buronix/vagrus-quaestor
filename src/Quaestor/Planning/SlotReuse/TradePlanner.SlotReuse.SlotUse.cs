using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private static partial class SlotReuseSearch
    {
        private static readonly bool CompareEmptySlots = true;
        private static readonly bool ComparePartialStacks = true;
        private static readonly bool RankOffersWithinReleasedInterval = true;
        private static readonly bool RankSlotOffersByMovement = false;
        private static readonly bool MixSlotOfferRankings = true;
        private const int SlotUseReplayLimit = 12;

        private readonly record struct SlotTrade(TradeRow Order, ResaleOption Option)
        {
            internal int Origin => Order.StopIndex;
            internal int Destination => Option.Destination;
            internal long Margin => Option.RankedMargin(Order.Units);
        }

        private readonly record struct SlotChange(int RemoveAt, TradeRow[] Orders, long Gain, bool PreservesSpace = false);

        /**
            <summary>Replays opportunities to leave slots briefly empty, refill partial stacks or reuse cargo capacity later.</summary>
        */
        private static CircuitState CompareSlotUse(CircuitState incumbent, CircuitInput input, ResaleOption[][][] purchases,
            Func<ILookup<int, TradeRow>, CircuitState> replay, CancellationToken cancellation)
        {
            var route = input.Stops;
            var rows = new List<TradeRow>();
            for (var step = incumbent.Last; step != null; step = step.Previous) rows.Add(step.Row);
            rows.Reverse();

            var quantitiesBought = Quantities(rows.Where(row => row.Purchase.HasValue));
            var quantitiesSold = Quantities(rows.Where(row => row.RankedProceeds.HasValue));
            var booked = rows.Select((row, index) => (Row: row, Index: index)).Where(item => item.Row.Purchase.HasValue).ToArray();
            var offers = new List<SlotTrade>();
            for (int origin = 0; origin < purchases.Length; origin++)
                foreach (var group in purchases[origin])
                    foreach (var option in group)
                    {
                        if (quantitiesBought.ContainsKey((route[origin].MarketId, option.Product.Id))) continue;
                        if (MakeTrade(origin, option, SaleRoom(option)) is { } offer) offers.Add(offer);
                    }
            var free = FreeSlotsByLeg(rows, route.Count, input.FreeSlots);
            bool Fits(int start, int end) => Enumerable.Range(start, Math.Max(0, end - start)).All(leg => free[leg] > 0);
            var carriedByGood = new Dictionary<string, int[]>();
            var mainCargo = input.Cargo.ToDictionary(lot => lot.GoodsId);
            var best = incumbent;
            SlotChange? waitingWinner = null;
            SlotChange? poolingWinner = null;

            if (CompareEmptySlots)
            {
                var changes = new List<SlotChange>();

                var byOrigin = offers.Where(offer => offer.Order.Units > PartialRoom(offer))
                    .GroupBy(offer => offer.Origin)
                    .Select(group => group.OrderByDescending(offer => SlotOfferScore(offer)).ToArray()).ToArray();
                var menus = new Dictionary<int, SlotTrade[]>();
                SlotTrade[] Menu(int lastResale)
                {
                    int limit = RankOffersWithinReleasedInterval ? lastResale : route.Count - 1;
                    if (!menus.TryGetValue(limit, out var menu))
                    {
                        var choices = new List<SlotTrade>();
                        foreach (var group in byOrigin)
                            choices.AddRange(Shortlist(group.Where(trade => trade.Destination <= limit), 6, 2));
                        menu = choices.ToArray();
                        menus.Add(limit, menu);
                    }
                    return menu;
                }
                AddSequences(-1, 0, route.Count - 1, 0);
                foreach (var item in booked)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int before = item.Index == 0 ? input.FreeSlots : rows[item.Index - 1].FreeMainSlots ?? input.FreeSlots;
                    if (before - item.Row.FreeMainSlots != 1) continue;

                    // Removing one booked slot lets its replacement start later. It need not fill the entire interval.
                    var old = item.Row.Purchase.Value;
                    AddSequences(item.Index, item.Row.StopIndex + 1, old.ResaleStopIndex, old.RankedProfit ?? old.Profit);
                }
                waitingWinner = Test(changes);

                decimal SlotOfferScore(SlotTrade offer) => RankSlotOffersByMovement
                    ? (decimal)offer.Margin / MovementBetween(route, offer.Origin, offer.Destination) : offer.Margin;

                IEnumerable<SlotTrade> Shortlist(IEnumerable<SlotTrade> eligible, int limit, int ratePlaces)
                {
                    if (!MixSlotOfferRankings) return eligible.OrderByDescending(SlotOfferScore).Take(limit);
                    var pool = eligible.ToArray();
                    var byMargin = pool.OrderByDescending(offer => offer.Margin).Take(limit - ratePlaces).ToArray();
                    var byRate = pool.Except(byMargin).OrderByDescending(offer =>
                        (decimal)offer.Margin / MovementBetween(route, offer.Origin, offer.Destination));
                    return byMargin.Concat(byRate.Take(ratePlaces));
                }

                void AddSequences(int remove, int after, int before, long oldMargin)
                {
                    var singleTrades = Menu(before);
                    foreach (var first in singleTrades.Where(trade => trade.Origin >= after && trade.Destination <= before &&
                        (remove >= 0 || Fits(trade.Origin, trade.Destination))))
                    {
                        if (first.Margin > oldMargin)
                            changes.Add(new SlotChange(remove, new[] { first.Order }, first.Margin - oldMargin));

                        // A second trade can start at the resale stop or at any later stop in the interval.
                        var next = Shortlist(singleTrades.Where(trade => trade.Origin >= first.Destination && trade.Destination <= before &&
                            (remove >= 0 || Fits(trade.Origin, trade.Destination)) &&
                            !(trade.Order.GoodsId == first.Order.GoodsId && trade.Order.MarketId == first.Order.MarketId)), 2, 1);
                        foreach (var second in next)
                        {
                            long gain = first.Margin + second.Margin - oldMargin;
                            if (gain > 0) changes.Add(new SlotChange(remove, new[] { first.Order, second.Order }, gain));
                        }
                    }
                }
            }

            if (ComparePartialStacks)
            {
                var changes = new List<SlotChange>();
                foreach (var group in offers.GroupBy(offer => (offer.Order.GoodsId, offer.Destination)))
                {
                    cancellation.ThrowIfCancellationRequested();
                    string good = group.Key.GoodsId;
                    int destination = group.Key.Destination;
                    var arrivals = group.OrderBy(offer => offer.Origin).ToArray();
                    int stack = arrivals[0].Order.StackSize;
                    int saleRoom = SaleRoom(arrivals[0].Option);

                    foreach (var offer in arrivals)
                    {
                        var addition = MakeTrade(offer.Origin, offer.Option, Math.Min(PartialRoom(offer), saleRoom));
                        if (addition is { } topUp)
                            changes.Add(new SlotChange(-1, new[] { topUp.Order }, topUp.Margin, PreservesSpace: true));
                    }
                    // Try one mixed stack at a shared outlet. Each pickup must pay for itself.
                    foreach (var seed in arrivals.Take(Math.Max(0, arrivals.Length - 1)))
                    {
                        var orders = new List<TradeRow>();
                        var origins = new HashSet<string>();
                        int remaining = Math.Min(stack, saleRoom);
                        long margin = 0;
                        foreach (var offer in arrivals.Where(offer => offer.Origin >= seed.Origin))
                        {
                            if (remaining <= 0 || origins.Contains(offer.Order.MarketId)) continue;
                            if (MakeTrade(offer.Origin, offer.Option, remaining) is not { } pickup) continue;
                            origins.Add(offer.Order.MarketId);
                            orders.Add(pickup.Order);
                            remaining -= pickup.Order.Units;
                            margin += pickup.Margin;
                        }
                        if (orders.Count < 2) continue;
                        if (Fits(seed.Origin, destination))
                            changes.Add(new SlotChange(-1, orders.ToArray(), margin));
                        foreach (var item in booked)
                        {
                            if (item.Row.GoodsId == good || seed.Origin > item.Row.StopIndex ||
                                item.Row.Purchase.Value.ResaleStopIndex < destination || !Fits(seed.Origin, item.Row.StopIndex)) continue;
                            int before = item.Index == 0 ? input.FreeSlots : rows[item.Index - 1].FreeMainSlots ?? input.FreeSlots;
                            if (before - item.Row.FreeMainSlots != 1) continue;
                            var old = item.Row.Purchase.Value;
                            long gain = margin - (old.RankedProfit ?? old.Profit);
                            if (gain > 0) changes.Add(new SlotChange(item.Index, orders.ToArray(), gain));
                        }
                    }
                }
                poolingWinner = Test(changes);
            }

            if (waitingWinner is { } waiting && poolingWinner is { } pooling &&
                (waiting.RemoveAt < 0 || pooling.RemoveAt < 0 || waiting.RemoveAt != pooling.RemoveAt))
                TryChange(new[] { waiting, pooling });

            return best;

            SlotChange? Test(IEnumerable<SlotChange> changes)
            {
                SlotChange? winner = null;
                long score = incumbent.RankedCash;
                foreach (var change in changes.OrderByDescending(change => change.Gain).Take(SlotUseReplayLimit))
                {
                    var candidate = TryChange(new[] { change });
                    if (candidate == null || candidate.RankedCash <= score) continue;
                    winner = change;
                    score = candidate.RankedCash;
                }
                return winner;
            }

            CircuitState TryChange(SlotChange[] changes)
            {
                cancellation.ThrowIfCancellationRequested();
                List<TradeRow> schedule = new(rows);
                foreach (int remove in changes.Select(change => change.RemoveAt).Where(index => index >= 0).OrderByDescending(index => index))
                    schedule.RemoveAt(remove);
                foreach (var change in changes) schedule.AddRange(change.Orders);
                var candidate = replay(schedule.ToLookup(row => row.StopIndex));
                if (candidate == null || candidate.Cash < incumbent.Cash || candidate.RankedCash <= incumbent.RankedCash) return null;

                var candidateRows = new List<TradeRow>();
                for (var step = candidate.Last; step != null; step = step.Previous) candidateRows.Add(step.Row);
                candidateRows.Reverse();
                if (!OrderKeys(schedule).SequenceEqual(OrderKeys(candidateRows))) return null;
                if (changes.Any(change => change.PreservesSpace))
                {
                    var candidateFree = FreeSlotsByLeg(candidateRows, route.Count, input.FreeSlots);
                    if (candidateFree.Where((space, index) => space < free[index]).Any()) return null;
                }

                if (candidate.RankedCash > best.RankedCash) best = candidate;
                return candidate;
            }

            int PartialRoom(SlotTrade offer)
            {
                string good = offer.Order.GoodsId;
                if (!carriedByGood.TryGetValue(good, out int[] main))
                {
                    var lot = mainCargo.GetValueOrDefault(good);
                    main = MainUnitsByLeg(rows, good, route.Count, lot.MainUnits, lot.Units - lot.MainUnits);
                    carriedByGood.Add(good, main);
                }
                int stack = offer.Order.StackSize;
                return Enumerable.Range(offer.Origin, offer.Destination - offer.Origin)
                    .Select(leg => main[leg] > 0 ? (stack - main[leg] % stack) % stack : 0).Min();
            }
            int SaleRoom(ResaleOption option) => MaxMarketStacks * option.Product.StackSize -
                quantitiesSold.GetValueOrDefault((route[option.Destination].MarketId, option.Product.Id));

            SlotTrade? MakeTrade(int origin, ResaleOption option, int limit)
            {
                var product = option.Product;
                int units = Math.Min(product.UnitsForOneSlot, limit);
                if (units <= 0 || option.Margin(units) <= 0 || option.RankedMargin(units) <= 0) return null;
                var order = new TradePurchase(product, route[option.Destination].MarketId, option.Margin(units), false,
                    RankedProfit: option.RankedMargin(units), ResaleStopIndex: option.Destination);
                return new SlotTrade(new TradeRow(product.Id, route[origin].MarketId, origin, units, product.StackSize,
                    0, 0, 0, 0, 0, null, Purchase: order), option);
            }
        }

        private static IEnumerable<(int Stop, string Good, int Units, int Resale, long Offer)> OrderKeys(IEnumerable<TradeRow> schedule) =>
            schedule.Where(row => row.Purchase.HasValue || row.Accept.HasValue ||
                (row.RankedProceeds.HasValue && row.PurchaseMarket == null && !row.SupplyPrerequisite))
                .Select(row => (row.StopIndex, row.GoodsId ?? "", row.Units, row.Purchase?.ResaleStopIndex ?? -1,
                    row.Accept?.Instance.ToInt64() ?? 0)).OrderBy(order => order);
        private static Dictionary<(string MarketId, string GoodsId), int> Quantities(IEnumerable<TradeRow> rows) =>
            rows.GroupBy(row => (row.MarketId, row.GoodsId)).ToDictionary(group => group.Key, group => group.Sum(row => row.Units));

        /**
            <summary>Tracks usable whole cargo slots after the orders at each stop.</summary>
        */
        private static int[] FreeSlotsByLeg(IEnumerable<TradeRow> rows, int stops, int initial)
        {
            var result = new int[stops];
            var visits = rows.ToLookup(row => row.StopIndex);
            for (int stop = 0; stop < stops; stop++)
            {
                foreach (var row in visits[stop]) initial = row.FreeMainSlots ?? initial;
                result[stop] = initial;
            }
            return result;
        }

        private static int[] MainUnitsByLeg(IEnumerable<TradeRow> rows, string good, int stops, int initial, int outsideMain)
        {
            var result = new int[stops];
            var visits = rows.Where(row => row.GoodsId == good && row.FreeMainSlots.HasValue).ToLookup(row => row.StopIndex);
            for (int stop = 0; stop < stops; stop++)
            {
                foreach (var row in visits[stop]) initial = Math.Max(0, row.After - outsideMain);
                result[stop] = initial;
            }
            return result;
        }
    }
}
