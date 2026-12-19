using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private readonly record struct Reassignment(int First, int FirstDestination, int Second, int SecondDestination,
        long ExpectedGain, long MovementSaved, long Uncertainty);

    /**
        <summary>Compares alternative sale allocations and replays only candidates that satisfy the shared market constraints.</summary>
    */
    private static CircuitState ImproveResaleAssignments(CircuitState incumbent, CircuitInput input,
        Func<ILookup<int, TradeRow>, CircuitState> replay, CancellationToken cancellation)
    {
        var rows = ReadPlan(incumbent.Last);
        var revised = incumbent;
        foreach (var choice in ResaleReassignments(rows, input, cancellation))
        {
            cancellation.ThrowIfCancellationRequested();
            var schedule = rows.ToArray();
            schedule[choice.First] = ChangeDestination(schedule[choice.First], choice.FirstDestination);
            if (choice.Second >= 0)
                schedule[choice.Second] = ChangeDestination(schedule[choice.Second], choice.SecondDestination);
            var candidate = replay(schedule.ToLookup(row => row.StopIndex));
            if (candidate == null || !Outranks(candidate, revised)) continue;
            if (candidate.SlotMovement > revised.SlotMovement &&
                candidate.RankedCash - revised.RankedCash <= choice.Uncertainty) continue;
            revised = candidate;
        }
        return revised;
    }

    private static IEnumerable<Reassignment> ResaleReassignments(IReadOnlyList<TradeRow> rows, CircuitInput input,
        CancellationToken cancellation)
    {
        var route = input.Stops;
        var purchases = Enumerable.Range(0, rows.Count).Where(index => rows[index].Purchase.HasValue).ToArray();
        var sold = MarketQuantities(rows.Where(row => row.RankedProceeds.HasValue));
        var single = new List<Reassignment>();
        var exchanges = new List<Reassignment>();
        var pairs = new List<Reassignment>();

        foreach (int index in purchases)
        {
            cancellation.ThrowIfCancellationRequested();
            var lot = rows[index];
            int old = lot.Purchase.Value.ResaleStopIndex;
            long proceeds = Proceeds(lot, old);
            foreach (int destination in OutletIndices(lot))
            {
                if (route[destination].MarketId == route[old].MarketId ||
                    sold.GetValueOrDefault((route[destination].MarketId, lot.GoodsId)) + lot.Units > MaxMarketStacks * lot.StackSize)
                    continue;
                long gain = Proceeds(lot, destination) - proceeds;
                if (gain <= 0) continue;
                long uncertainty = Math.Max(Discount(lot, old, lot.Units), Discount(lot, destination, lot.Units));
                single.Add(new Reassignment(index, destination, -1, 0, gain, MovementSaved(lot, old, destination), uncertainty));
            }
        }

        // Releasing both old reservations together permits otherwise blocked exchanges of unequal lots.
        foreach (var group in purchases.GroupBy(index => rows[index].GoodsId))
            foreach (int first in group)
                foreach (int second in group.Where(index => index > first))
                {
                    cancellation.ThrowIfCancellationRequested();
                    var a = rows[first];
                    var b = rows[second];
                    int oldA = a.Purchase.Value.ResaleStopIndex;
                    int oldB = b.Purchase.Value.ResaleStopIndex;
                    long previous = Proceeds(a, oldA) + Proceeds(b, oldB);
                    if (oldA != oldB)
                    {
                        int netUnits = Math.Abs(a.Units - b.Units);
                        long uncertainty = Math.Max(Discount(a, oldA, netUnits), Discount(b, oldB, netUnits));
                        AddPair(exchanges, oldB, oldA, uncertainty);
                    }
                    if (a.Units == b.Units) continue;
                    var otherA = OutletIndices(a).OrderByDescending(index => Proceeds(a, index)).Take(4).ToArray();
                    var otherB = OutletIndices(b).OrderByDescending(index => Proceeds(b, index)).Take(4).ToArray();
                    foreach (int toA in otherA)
                        foreach (int toB in otherB)
                        {
                            if (toA == oldB && toB == oldA) continue;
                            long uncertainty = Math.Max(Math.Max(Discount(a, oldA, a.Units), Discount(a, toA, a.Units)),
                                Math.Max(Discount(b, oldB, b.Units), Discount(b, toB, b.Units)));
                            AddPair(pairs, toA, toB, uncertainty);
                        }

                    void AddPair(List<Reassignment> choices, int toA, int toB, long uncertainty)
                    {
                        if (route[toA].MarketId == route[toB].MarketId || !Fits(toA, a.Units) || !Fits(toB, b.Units)) return;
                        long proceedsA = Proceeds(a, toA);
                        long proceedsB = Proceeds(b, toB);
                        if (proceedsA <= 0 || proceedsB <= 0) return;
                        long gain = proceedsA + proceedsB - previous;
                        long saved = MovementSaved(a, oldA, toA) + MovementSaved(b, oldB, toB);
                        if (gain > 0 || (gain == 0 && saved > 0)) choices.Add(new Reassignment(first, toA, second, toB, gain, saved, uncertainty));
                    }

                    bool Fits(int destination, int units)
                    {
                        var market = route[destination].MarketId;
                        int used = sold.GetValueOrDefault((market, a.GoodsId));
                        if (market == route[oldA].MarketId) used -= a.Units;
                        if (market == route[oldB].MarketId) used -= b.Units;
                        return used + units <= MaxMarketStacks * a.StackSize;
                    }
                }

        return Best(exchanges, 3).Concat(Best(pairs, 1)).Concat(Best(single, 2));

        static IEnumerable<Reassignment> Best(IEnumerable<Reassignment> choices, int count) =>
            choices.OrderByDescending(choice => choice.ExpectedGain).ThenByDescending(choice => choice.MovementSaved).Take(count);

        IEnumerable<int> OutletIndices(TradeRow row) => Enumerable.Range(row.StopIndex + 1, route.Count - row.StopIndex - 1)
            .Where(index => index != row.Purchase.Value.ResaleStopIndex && Proceeds(row, index) > 0);

        long Proceeds(TradeRow row, int destination)
        {
            var stop = route[destination];
            if (destination <= row.StopIndex || stop.MarketId == row.MarketId || stop.Days == null ||
                !SalePrices(stop).TryGetValue(row.GoodsId, out var quote)) return 0;
            return (long)(RankSalePrice(quote, stop, input.MarketStockLifetime) * row.Units);
        }

        long Discount(TradeRow row, int destination, int units)
        {
            var stop = route[destination];
            if (!SalePrices(stop).TryGetValue(row.GoodsId, out var quote)) return 0;
            return (long)quote.PerUnit * units - (long)(RankSalePrice(quote, stop, input.MarketStockLifetime) * units);
        }

        long MovementSaved(TradeRow row, int old, int destination) => Stacks(row.Units, row.StackSize) *
            (MovementBetween(route, row.StopIndex, old) - MovementBetween(route, row.StopIndex, destination));
    }
}
