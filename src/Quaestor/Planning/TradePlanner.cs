using System;
using System.Collections.Generic;
using System.Linq;

namespace VagrusQuaestor;

/**
    <summary>Projects sales and faction deliveries from managed snapshots of the caravan and its itinerary.</summary>
*/
internal static partial class TradePlanner
{
    internal readonly record struct CargoLot(string GoodsId, int Units, int StackSize, int OccupiedMainSlots,
        bool Supply = false, int MainUnits = 0);
    internal readonly record struct Price(int PerUnit, int Age);
    internal readonly record struct Stop(string MarketId, IReadOnlyDictionary<string, Price> Prices,
        IReadOnlyDictionary<string, Price> LivePrices = null, SupplyStock Supplies = default,
        IReadOnlyDictionary<string, MarketBrowse.Product> Stock = null, long? Movement = null, int? Days = null);
    internal readonly record struct Requirement(string GoodsId, int Units, int StackSize);
    internal readonly record struct Contract(string FactionName, string MarketId, int Deadline, int Payment,
        bool OtherRequirements, IReadOnlyList<Requirement> Goods, string FactionId, IntPtr Instance,
        bool CanTurnInHere = true);
    internal readonly record struct Delivery(string FactionName, string Pending, int Deadline, bool FirstRow, string FactionId,
        IntPtr Instance, bool Projected = false);
    internal readonly record struct TradePurchase(MarketBrowse.Product Product, string ResaleMarket, long Profit, bool CanBuy,
        bool ForecastStock = false, int? CarryDays = null, long? RankedProfit = null, int ResaleStopIndex = -1);
    /**
        <summary>Projected trade or delivery row used by the planner, replay validation and the Tabula display.</summary>
    */
    internal readonly record struct TradeRow(string GoodsId, string MarketId, int StopIndex, int Units, int StackSize, int Before,
        int PerUnit, int Age, int PricedMarkets, int Total, int? FreeMainSlots, long TotalCash = 0, Delivery? TurnIn = null,
        MissionAcceptance? Accept = null, SupplyPurchase? Buy = null, bool SupplyPrerequisite = false,
        int PurchaseRoom = 0, TradePurchase? Purchase = null, bool? CanSell = null, int? PriceAgeOnArrival = null,
        string PurchaseMarket = null, long? RankedProceeds = null)
    {
        public int After => Buy.HasValue || Purchase.HasValue ? Before + Units : TurnIn?.Pending == null ? Before - Units : Before;
    }

    /**
        <summary>Projects carried cargo sales and applicable deliveries using the historical quotes in itinerary order.</summary>
    */
    public static List<TradeRow> Plan(IReadOnlyList<CargoLot> cargo, IReadOnlyList<Stop> stops, int? freeSlots, int startingCash,
        IReadOnlyList<Contract> contracts, int day, out int offRoute, ProvisionBudget provisions = default,
        bool mandatoryOnly = false, int marketCycle = int.MaxValue)
    {
        var rows = new List<TradeRow>();
        var cargoRemaining = cargo.ToDictionary(lot => lot.GoodsId,
            lot => (lot.Units, lot.OccupiedMainSlots, lot.MainUnits));
        // Reserve contract goods before ranking markets. Keep original cargo for the route-order projection.
        var saleableUnits = cargo.ToDictionary(lot => lot.GoodsId, lot => lot.Units);
        offRoute = PlanDeliveries(contracts, stops, saleableUnits, rows, day);
        var earlySales = new HashSet<string>();
        PlanProvisions(provisions, cargo, stops, saleableUnits, rows, freeSlots, startingCash, earlySales);
        foreach (var lot in cargo)
        {
            if (mandatoryOnly) break;
            int remaining = saleableUnits[lot.GoodsId];
            if (remaining <= 0 || lot.StackSize <= 0 || lot.Supply) continue;
            var candidates = new List<(int StopIndex, Price Quote, decimal RankedUnitPrice)>();
            // Repeated visits to the same market share one sale allowance in this plan.
            var pricedMarkets = new HashSet<string>();
            for (int i = 0; i < stops.Count; i++)
            {
                var stop = stops[i];
                if (!pricedMarkets.Add(stop.MarketId) || (i == 0 && earlySales.Contains(lot.GoodsId)) ||
                    !SalePrices(stop).TryGetValue(lot.GoodsId, out var price) || price.PerUnit <= 0) continue;
                candidates.Add((i, price, RankSalePrice(price, stop, marketCycle)));
            }
            foreach (var (index, quote, rankedUnitPrice) in candidates.OrderByDescending(candidate => candidate.RankedUnitPrice)
                .ThenBy(candidate => candidate.StopIndex))
            {
                if (remaining == 0) break;
                int units = (int)Math.Min(remaining, 2L * lot.StackSize);
                if ((long)quote.PerUnit * units > int.MaxValue) continue;
                rows.Add(new TradeRow(lot.GoodsId, stops[index].MarketId, index, units, lot.StackSize, 0,
                    quote.PerUnit, quote.Age, candidates.Count, quote.PerUnit * units, null,
                    PriceAgeOnArrival: PriceAgeOnArrival(quote, stops[index]), RankedProceeds: (long)(rankedUnitPrice * units)));
                remaining -= units;
            }
        }
        // Price determines allocation. Travel order determines the cash and cargo visible after each row.
        var ordered = rows.OrderBy(row => row.StopIndex)
            .ThenBy(row => row.TurnIn.HasValue ? 0 : row.SupplyPrerequisite ? 1 : row.Buy.HasValue ? 2 : 3)
            .ThenBy(row => row.TurnIn?.Pending != null)
            .ThenByDescending(row => row.TurnIn == null && !row.SupplyPrerequisite && row.Buy == null ? row.Total : 0)
            .ThenBy(row => row.TurnIn == null && !row.SupplyPrerequisite ? row.GoodsId : "", StringComparer.Ordinal).ToList();
        long totalCash = startingCash;
        for (int i = 0; i < ordered.Count; i++)
        {
            ordered[i] = ProjectRow(ordered[i], cargoRemaining, ref freeSlots, ref totalCash);
        }
        return ordered;
    }

    private static IReadOnlyDictionary<string, Price> SalePrices(Stop stop) => stop.LivePrices ?? stop.Prices;

    private static int? PriceAgeOnArrival(Price quote, Stop stop) =>
        stop.Days is int days ? (int)Math.Min(int.MaxValue, (long)quote.Age + days) : null;

    /**
        <summary>Adjusts the ranking value of a historical sale quote for uncertainty while retaining the displayed nominal price.</summary>
    */
    private static decimal RankSalePrice(Price quote, Stop stop, int marketCycle)
    {
        int horizon = Math.Max(1, marketCycle);
        int age = PriceAgeOnArrival(quote, stop) ?? quote.Age;
        // Use the same capped uncertainty allowance for carried cargo and new purchases.
        return age <= horizon ? quote.PerUnit : quote.PerUnit * 0.90m;
    }

    private static TradeRow ProjectRow(TradeRow row,
        Dictionary<string, (int Units, int OccupiedMainSlots, int MainUnits)> cargo, ref int? freeSlots, ref long totalCash)
    {
        if (row.Buy.HasValue)
        {
            int spaceNeeded = Math.Max(0, row.Units - row.PurchaseRoom);
            if (spaceNeeded > 0) freeSlots -= (int)((spaceNeeded + (long)row.StackSize - 1) / row.StackSize);
        }
        else
        {
            cargo.TryGetValue(row.GoodsId, out var remaining);
            row = row with { Before = remaining.Units };
            if (row.After < row.Before)
            {
                int stacks = row.StackSize > 0 ? (int)(((long)row.After + row.StackSize - 1) / row.StackSize) :
                    remaining.OccupiedMainSlots;
                int occupiedAfter = Math.Min(remaining.OccupiedMainSlots, stacks);
                freeSlots += remaining.OccupiedMainSlots - occupiedAfter;
                cargo[row.GoodsId] = (row.After, occupiedAfter, Math.Max(0, remaining.MainUnits - row.Units));
            }
        }
        totalCash += row.Total;
        return row with { FreeMainSlots = freeSlots, TotalCash = totalCash };
    }

    private static int PlanDeliveries(IReadOnlyList<Contract> contracts, IReadOnlyList<Stop> stops,
        Dictionary<string, int> saleableUnits, List<TradeRow> rows, int day)
    {
        var stopIndices = new Dictionary<string, int>();
        for (int i = 0; i < stops.Count; i++) stopIndices.TryAdd(stops[i].MarketId, i);
        int offRoute = 0;
        var ranked = contracts.Select(contract =>
                (Contract: contract, Stop: stopIndices.TryGetValue(contract.MarketId, out int stop) ? stop : -1))
            .OrderBy(item => item.Contract.Deadline > 0 ? item.Contract.Deadline : int.MaxValue)
            .ThenBy(item => item.Stop >= 0 ? item.Stop : int.MaxValue);
        foreach (var (contract, stop) in ranked)
        {
            bool missingGoods = false;
            foreach (var requirement in contract.Goods)
            {
                saleableUnits.TryGetValue(requirement.GoodsId, out int available);
                missingGoods |= available < requirement.Units;
                saleableUnits[requirement.GoodsId] = Math.Max(0, available - requirement.Units);
            }
            if (stop < 0)
            {
                offRoute++;
                continue;
            }
            string pending = null;
            if (missingGoods) pending = "Missing cargo";
            else if (contract.OtherRequirements) pending = "Other requirements pending";
            else if (day > 0 && contract.Deadline > 0 && day > contract.Deadline) pending = "Past deadline";
            else if (day > 0 && contract.Deadline > 0 && stops[stop].Days is int days &&
                (long)day + days > contract.Deadline) pending = "ETA exceeds deadline";
            else if (!contract.CanTurnInHere) pending = "Turn-in unavailable";

            // Several material rows belong to one contract. Credit its nominal reward on the final row.
            for (int i = 0; i < contract.Goods.Count; i++)
            {
                var requirement = contract.Goods[i];
                int payment = pending == null && i == contract.Goods.Count - 1 ? Math.Max(0, contract.Payment) : 0;
                rows.Add(new TradeRow(requirement.GoodsId, contract.MarketId, stop, requirement.Units, requirement.StackSize,
                    0, 0, 0, 0, payment, null, TurnIn: new Delivery(contract.FactionName, pending, contract.Deadline, i == 0,
                        contract.FactionId, contract.Instance)));
            }
        }
        return offRoute;
    }
}
