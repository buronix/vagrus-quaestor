using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private readonly record struct DepartureChange(TradeRow Lot, ResaleOption? Resale, long Allowance,
        long MovementSaved, long QuotedLoss);

    /**
        <summary>Replays selected departure alternatives to recover useful purchases and sales that local pruning may have missed.</summary>
    */
    private static CircuitState ImproveDeparture(CircuitState incumbent, CircuitInput input, ResaleOption[][][] purchases,
        Func<IEnumerable<TradeRow>, CircuitState> replay, CancellationToken cancellation)
    {
        var route = input.Stops;
        var rows = ReadPlan(incumbent.Last);
        var departure = rows.TakeWhile(row => row.StopIndex == 0).ToArray();
        var changes = new List<DepartureChange>();
        foreach (var row in departure.Where(row => row.Purchase.HasValue))
        {
            var purchase = row.Purchase.Value;
            var options = purchases[0].First(group => group[0].Product.Id == row.GoodsId);
            var booked = options.First(option => option.Destination == purchase.ResaleStopIndex);
            int slots = Stacks(row.Units, row.StackSize);
            foreach (var option in options.Where(option => option.Destination < booked.Destination && option.RankedMargin(row.Units) > 0))
            {
                long allowance = Math.Max(booked.QuoteDiscount(row.Units), option.QuoteDiscount(row.Units));
                long saved = MovementBetween(route, option.Destination, booked.Destination) * slots;
                changes.Add(new DepartureChange(row, option, allowance, saved,
                    booked.RankedProceeds(row.Units) - option.RankedProceeds(row.Units)));
            }
            changes.Add(new DepartureChange(row, null, 0,
                MovementBetween(route, 0, booked.Destination) * slots, booked.RankedMargin(row.Units)));
        }

        // Estimate turnover to shortlist alternatives. Only the complete replay can change the plan.
        var estimates = changes.Select(change => (Change: change, Turnover: ReleasedTurnover(change, rows, input, purchases)))
            .OrderByDescending(item => item.Turnover - item.Change.QuotedLoss)
            .ThenByDescending(item => item.Change.MovementSaved).ToList();
        var trials = estimates.Where(item => item.Turnover > 0 && item.Turnover > item.Change.QuotedLoss)
            .Select(item => item.Change).Take(1).ToList();
        var closeQuote = changes.Where(change => change.Resale.HasValue && change.QuotedLoss <= change.Allowance)
            .OrderByDescending(change => change.MovementSaved).Take(1);
        foreach (var change in closeQuote)
            if (!trials.Contains(change)) trials.Add(change);
        if (trials.Count == 0 && estimates.Count > 0) trials.Add(estimates[0].Change);

        var completed = new List<(CircuitState State, long Allowance)> { (incumbent, 0) };
        foreach (var change in trials)
        {
            cancellation.ThrowIfCancellationRequested();
            var actions = departure.Where(row => row != change.Lot).ToList();
            if (change.Resale is { } resale)
                actions.Insert(Array.IndexOf(departure, change.Lot), ChangeDestination(change.Lot, resale.Destination));
            var candidate = replay(actions);
            if (candidate == null) continue;
            long allowance = CarriedSales(incumbent.Last).SequenceEqual(CarriedSales(candidate.Last)) ? change.Allowance : 0;
            completed.Add((candidate, allowance));
        }
        long strongest = completed.Max(item => item.State.RankedCash);
        return completed.Where(item => strongest - item.State.RankedCash <= item.Allowance)
            .OrderBy(item => item.State.SlotMovement).ThenByDescending(item => item.State.RankedCash).First().State;
    }

    private static IEnumerable<(int Stop, string Good, int Units)> CarriedSales(PlanStep step)
    {
        for (; step != null; step = step.Previous)
            if (IsCarriedSale(step.Row)) yield return (step.Row.StopIndex, step.Row.GoodsId, step.Row.Units);
    }

    private static bool IsCarriedSale(TradeRow row) =>
        row.RankedProceeds.HasValue && row.PurchaseMarket == null && !row.SupplyPrerequisite;

    private static long ReleasedTurnover(DepartureChange change, IReadOnlyList<TradeRow> plan, CircuitInput input,
        ResaleOption[][][] purchases)
    {
        var lot = change.Lot;
        int first = change.Resale?.Destination ?? 1;
        int last = lot.Purchase.Value.ResaleStopIndex;
        if (first >= last) return 0;

        var route = input.Stops;
        var bought = MarketQuantities(plan.Where(row => row.Purchase.HasValue));
        var sold = MarketQuantities(plan.Where(row => row.RankedProceeds.HasValue));
        var free = new int[route.Count];
        var cash = new long[route.Count];
        int slots = input.FreeSlots;
        long remainingCash = input.Cash;
        var visits = plan.ToLookup(row => row.StopIndex);
        for (int index = 0; index < route.Count; index++)
        {
            foreach (var row in visits[index])
            {
                slots = row.FreeMainSlots ?? slots;
                remainingCash = row.TotalCash;
            }
            free[index] = slots;
            cash[index] = remainingCash;
        }

        var originalSale = (route[last].MarketId, lot.GoodsId);
        sold[originalSale] -= lot.Units;
        if (change.Resale is { } resale)
        {
            var earlierSale = (route[resale.Destination].MarketId, lot.GoodsId);
            sold[earlierSale] = sold.GetValueOrDefault(earlierSale) + lot.Units;
        }
        else
            bought[(route[0].MarketId, lot.GoodsId)] -= lot.Units;

        var turnover = new long[route.Count];
        for (int origin = last - 1; origin >= first; origin--)
        {
            turnover[origin] = turnover[origin + 1];
            foreach (var options in purchases[origin])
                foreach (var option in options)
                {
                    if (option.Destination > last) continue;
                    // Credit an extra slot only when the incumbent runs out of space during the trade.
                    if (!Enumerable.Range(origin, option.Destination - origin).Any(leg => free[leg] <= 0)) continue;
                    var product = option.Product;
                    int stock = product.ComparisonQuantity - bought.GetValueOrDefault((route[origin].MarketId, product.Id));
                    int room = product.StackSize * MaxMarketStacks - sold.GetValueOrDefault((route[option.Destination].MarketId, product.Id));
                    int units = product.AffordableQuantity(Math.Min(product.StackSize, Math.Min(stock, room)), cash[origin]);
                    if (units <= 0) continue;
                    long margin = option.RankedMargin(units);
                    if (margin > 0) turnover[origin] = Math.Max(turnover[origin], margin + turnover[option.Destination]);
                }
        }
        return turnover[first];
    }

    private static Dictionary<(string Market, string Good), int> MarketQuantities(IEnumerable<TradeRow> rows) =>
        rows.GroupBy(row => (row.MarketId, row.GoodsId)).ToDictionary(group => group.Key, group => group.Sum(row => row.Units));

    private static TradeRow ChangeDestination(TradeRow row, int destination) =>
        row with { Purchase = row.Purchase.Value with { ResaleStopIndex = destination } };

    private static List<TradeRow> ReadPlan(PlanStep last)
    {
        var rows = new List<TradeRow>();
        for (var step = last; step != null; step = step.Previous) rows.Add(step.Row);
        rows.Reverse();
        return rows;
    }
}
