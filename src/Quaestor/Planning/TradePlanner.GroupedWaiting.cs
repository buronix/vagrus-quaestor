using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private const int WaitingGroupLimit = 2;
    private const int WaitingLotsPerGroup = 5;

    private readonly record struct WaitingLot(int RowIndex, int Origin, int Destination, int AddedSlots,
        long RankedProfit, long SlotMovement);
    private readonly record struct WaitingGroup(WaitingLot[] Lots, long RemainingMovement, long RankedProfit);

    /**
        <summary>Tests postponing related purchases that compete for the same full cargo space.</summary>
        <returns>A verified improvement, or null when the existing plan should remain selected.</returns>
    */
    private static CircuitState CompareGroupedWaiting(IReadOnlyList<TradeRow> incumbent, CircuitInput input, long mainSlots,
        Func<int, ILookup<int, TradeRow>, CircuitState> replay,
        Func<CircuitState, int, CircuitState> searchBpp, CancellationToken cancellation)
    {
        var groups = FindWaitingGroups(incumbent, input, cancellation);
        if (groups.Length == 0) return null;

        var original = ReplayComparablePlan(incumbent, input, mainSlots, replay);
        if (original == null) return null;

        var supplyGoods = SupplyGoods(input);
        var best = original;
        foreach (var group in groups)
        {
            cancellation.ThrowIfCancellationRequested();
            int through = group.Lots.Max(lot => lot.Origin);
            var omitted = group.Lots.Select(lot => lot.RowIndex).ToHashSet();
            // Replay all other orders through the edited stops, including shared stock and sale reservations.
            var orders = incumbent.TakeWhile(row => row.StopIndex <= through)
                .Where((row, index) => !omitted.Contains(index) && IsScheduledOrder(row));
            var prefix = replay(through, orders.ToLookup(row => row.StopIndex));
            if (prefix == null) continue;

            Compare(searchBpp(prefix, through + 1));
            Compare(SlotReuseSearch.PlanCircuit(input, cancellation, prefix, through + 1));
        }
        return best == original ? null : best;

        void Compare(CircuitState candidate)
        {
            best = VerifyBetterContinuation(original, best, candidate, input.Stops.Count - 1, supplyGoods, replay);
        }
    }

    /**
        <summary>Replays a modified trade sequence against the shared inventory, price and capacity constraints.</summary>
    */
    private static CircuitState ReplayComparablePlan(IReadOnlyList<TradeRow> rows, CircuitInput input, long mainSlots,
        Func<int, ILookup<int, TradeRow>, CircuitState> replay)
    {
        var state = replay(input.Stops.Count - 1, rows.Where(IsScheduledOrder).ToLookup(row => row.StopIndex));
        return state != null && state.Cash == (rows.Count == 0 ? input.Cash : rows[^1].TotalCash) &&
            state.RankedCash == EndingRankedCash(rows, input.Cash) &&
            state.SlotMovement == OccupiedSlotMovement(rows, input, mainSlots) ? state : null;
    }

    private static HashSet<string> SupplyGoods(CircuitInput input)
    {
        var goods = input.Cargo.Where(lot => lot.Supply).Select(lot => lot.GoodsId).ToHashSet();
        goods.Add(input.Provisions.GoodsId);
        return goods;
    }

    /**
        <summary>Accepts a higher-ranked continuation only when the shared ledger verifies its economics and ending cargo.</summary>
    */
    private static CircuitState VerifyBetterContinuation(CircuitState original, CircuitState best, CircuitState candidate,
        int lastStop, HashSet<string> supplyGoods, Func<int, ILookup<int, TradeRow>, CircuitState> replay)
    {
        if (candidate == null || !Outranks(candidate, best) || candidate.Cash < original.Cash ||
            candidate.SlotMovement > original.SlotMovement || !SameEndingCargo(original, candidate, supplyGoods)) return best;

        var verified = replay(lastStop, ReadPlanRows(candidate).Where(IsScheduledOrder).ToLookup(row => row.StopIndex));
        return verified != null && verified.Cash == candidate.Cash && verified.RankedCash == candidate.RankedCash &&
            verified.SlotMovement == candidate.SlotMovement && SameEndingCargo(original, verified, supplyGoods) ? verified : best;
    }

    private static bool SameEndingCargo(CircuitState original, CircuitState candidate, HashSet<string> supplyGoods) =>
        original.Cargo.Keys.Union(candidate.Cargo.Keys).Where(good => !supplyGoods.Contains(good)).All(good =>
        {
            original.Cargo.TryGetValue(good, out var before);
            candidate.Cargo.TryGetValue(good, out var after);
            return before.Units == after.Units && before.MainUnits == after.MainUnits;
        });

    /**
        <summary>Identifies overlapping purchases that can be deferred together to recover more valuable later cargo uses.</summary>
    */
    private static WaitingGroup[] FindWaitingGroups(IReadOnlyList<TradeRow> rows, CircuitInput input,
        CancellationToken cancellation)
    {
        var route = input.Stops;
        var (lots, freeByStop) = MeasurePurchaseOccupancy(rows, input);
        if (lots.Count < 2) return Array.Empty<WaitingGroup>();

        var byOrigin = lots.ToLookup(lot => lot.Origin);
        var groups = new Dictionary<string, WaitingGroup>();
        for (int origin = 1; origin + 2 < route.Count; origin++)
        {
            cancellation.ThrowIfCancellationRequested();
            var window = byOrigin[origin].Concat(byOrigin[origin + 1])
                .OrderBy(lot => lot.RankedProfit / (decimal)lot.SlotMovement)
                .ThenByDescending(lot => lot.SlotMovement).ToArray();
            // A full leg identifies capacity the surrounding purchases are competing to use.
            for (int leg = origin + 1; leg < route.Count - 1; leg++)
            {
                if (freeByStop[leg] > 0) continue;
                var group = window.Where(lot => lot.Destination > leg).Take(WaitingLotsPerGroup).ToArray();
                if (group.Length < 2) break;
                string key = string.Join(",", group.Select(lot => lot.RowIndex).OrderBy(index => index));
                long remaining = group.Sum(lot => lot.AddedSlots * MovementBetween(route, leg, lot.Destination));
                if (!groups.TryGetValue(key, out var previous) || remaining > previous.RemainingMovement)
                    groups[key] = new WaitingGroup(group, remaining, group.Sum(lot => lot.RankedProfit));
            }
        }
        return groups.Values.OrderByDescending(group => group.RemainingMovement / (decimal)group.RankedProfit)
            .ThenByDescending(group => group.RemainingMovement).Take(WaitingGroupLimit).ToArray();
    }

    private static (List<WaitingLot> Lots, int[] FreeByStop) MeasurePurchaseOccupancy(
        IReadOnlyList<TradeRow> rows, CircuitInput input)
    {
        var route = input.Stops;
        int[] freeByStop = new int[route.Count];
        var lots = new List<WaitingLot>();
        int nextRow = 0;
        int free = input.FreeSlots;
        for (int stop = 0; stop < route.Count; stop++)
        {
            while (nextRow < rows.Count && rows[nextRow].StopIndex <= stop)
            {
                var row = rows[nextRow];
                int remaining = row.FreeMainSlots ?? free;
                int added = free - remaining;
                if (stop > 0 && added > 0 && row.Purchase is { RankedProfit: > 0, CarryDays: > 0 } purchase)
                    lots.Add(new WaitingLot(nextRow, stop, purchase.ResaleStopIndex, added, purchase.RankedProfit.Value,
                        added * MovementBetween(route, stop, purchase.ResaleStopIndex)));
                free = remaining;
                nextRow++;
            }
            freeByStop[stop] = free;
        }
        return (lots, freeByStop);
    }
}
