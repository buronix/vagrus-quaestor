using System;
using System.Collections.Generic;
using System.Linq;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    internal readonly record struct ProvisionBudget(string Destination, int? Days, int Usable, int Target,
        string GoodsId, int StackSize, int Stock, int Price, int PartialRoom, ProvisionForecast Forecast = default,
        int? MainSupplyUnits = null)
    {
        internal int Deficit => Math.Max(0, Target - Usable);
        internal bool NeedsProvisions => Destination != null && (!Days.HasValue || Deficit > 0);
    }

    internal readonly record struct SupplyPurchase(string Destination, int Days, int Usable, int Target, int Shortfall,
        bool CanBuy, ProvisionForecast Forecast);

    internal readonly record struct SupplyStock(int? Units, int? Age)
    {
        private const int MaxAgeAtArrival = 7;

        internal SupplyStock AtArrival(int days) =>
            Age is int age && (long)age + days > MaxAgeAtArrival ? this with { Units = null } : this;
    }

    internal readonly record struct ProvisionLeg(string Market, int Nights, SupplyStock Stock);
    internal readonly record struct ProvisionForecast(int Target, string Through, string Risk, SupplyStock RiskStock);

    public static int ProvisionTarget(int days, int dailyConsumption) =>
        (int)Math.Min(int.MaxValue, (days + 1L) * Math.Max(0, dailyConsumption));

    /**
        <summary>Projects the supply requirement along consecutive legs, including the reserve used for departure planning.</summary>
    */
    public static ProvisionForecast ForecastProvisions(IReadOnlyList<ProvisionLeg> legs, int dailyConsumption)
    {
        if (legs.Count == 0) return default;
        int reserve = Math.Max(0, dailyConsumption);
        int last = legs.Count - 1;
        bool uncertainRefill = false;
        for (int i = 0; i < last; i++)
        {
            if (legs[i].Stock.Units.HasValue) continue;
            // An unknown observation is a warning. A confirmed shortage can justify buying earlier.
            last = i;
            uncertainRefill = true;
            break;
        }

        long required = ProvisionTarget(legs[last].Nights, reserve);
        string through = legs[last].Market;
        string risk = uncertainRefill ? through : null;
        SupplyStock riskStock = uncertainRefill ? legs[last].Stock : default;
        for (int i = last - 1; i >= 0; i--)
        {
            var leg = legs[i];
            long carry = Math.Max(reserve, required - (leg.Stock.Units ?? 0));
            if (carry == reserve)
            {
                through = leg.Market;
                risk = null;
                riskStock = default;
            }
            else if (risk == null || !leg.Stock.Units.HasValue ||
                (long)leg.Stock.Units.Value < (long)legs[i + 1].Nights * reserve)
            {
                risk = leg.Market;
                riskStock = leg.Stock;
            }
            // Keep a single arrival reserve and carry only what the next stop cannot replenish.
            required = Math.Min(int.MaxValue, carry + (long)leg.Nights * reserve);
        }
        return new ProvisionForecast((int)required, through, risk, riskStock);
    }

    internal static int FillSupplyStack(int quantity, int onBoard, int stack, int capacity)
    {
        if (quantity <= 0 || stack <= 0) return quantity;
        long after = (long)onBoard + quantity;
        int padding = (int)((stack - after % stack) % stack);
        return (long)quantity + padding <= capacity ? quantity + padding : quantity;
    }

    /**
        <summary>Reserves space and money for the required departure supplies before optional trades are selected.</summary>
    */
    private static void PlanProvisions(ProvisionBudget budget, IReadOnlyList<CargoLot> cargo, IReadOnlyList<Stop> stops,
        Dictionary<string, int> saleableUnits, List<TradeRow> rows, int? freeSlots, int startingCash, HashSet<string> earlySales)
    {
        if (budget.Destination == null || budget.Days is not int days || budget.Deficit <= 0 || stops.Count == 0) return;

        var local = stops[0];
        var remaining = cargo.ToDictionary(lot => lot.GoodsId,
            lot => (lot.Units, lot.OccupiedMainSlots, lot.MainUnits));
        long cash = startingCash;
        var deliveries = rows.Where(row => row.StopIndex == 0 && row.TurnIn.HasValue).ToList();
        foreach (var delivery in deliveries) ProjectRow(delivery, remaining, ref freeSlots, ref cash);

        int supplyRoom = budget.PartialRoom;
        if (budget.GoodsId != null && deliveries.Any(row => row.GoodsId == budget.GoodsId && row.TurnIn?.Pending == null) &&
            remaining.TryGetValue(budget.GoodsId, out var provisions))
            supplyRoom = Math.Max(0, provisions.OccupiedMainSlots * budget.StackSize - provisions.MainUnits);
        int PurchaseLimit(int? slots, long balance, int room) => slots.HasValue && budget.Price > 0 && budget.StackSize > 0
            ? (int)Math.Min(Math.Min(budget.Stock, int.MaxValue / budget.Price),
                Math.Min((long)Math.Max(0, slots.Value) * budget.StackSize + room, Math.Max(0, balance) / budget.Price)) : 0;
        int stockTarget = Math.Min(budget.Stock, budget.Deficit);
        int Buyable(int? slots, long balance, int room) => Math.Min(stockTarget, PurchaseLimit(slots, balance, room));
        int liveQuantity = PurchaseLimit(freeSlots, cash, supplyRoom);
        bool hasLocalDelivery = deliveries.Any(row => row.TurnIn?.Pending == null);

        if (freeSlots.HasValue && budget.Price > 0 && budget.StackSize > 0 && Buyable(freeSlots, cash, supplyRoom) < stockTarget)
        {
            long Cost(CargoLot lot)
            {
                var price = local.LivePrices[lot.GoodsId].PerUnit;
                var future = stops.Skip(1).Select(stop => stop.Prices.TryGetValue(lot.GoodsId, out var quote) ? quote.PerUnit : 0);
                return (long)Math.Max(0, future.DefaultIfEmpty().Max() - price) * lot.StackSize;
            }

            int MaxSale(CargoLot lot) => (int)Math.Min(Math.Min(saleableUnits[lot.GoodsId], remaining[lot.GoodsId].MainUnits),
                Math.Min(2L * lot.StackSize, int.MaxValue / local.LivePrices[lot.GoodsId].PerUnit));
            int ReleasableSlots(CargoLot lot, int units)
            {
                var balance = remaining[lot.GoodsId];
                int occupiedAfter = (int)((balance.Units - units + (long)lot.StackSize - 1) / lot.StackSize);
                return Math.Max(0, balance.OccupiedMainSlots - occupiedAfter);
            }

            var candidates = cargo.Where(lot => !lot.Supply && lot.StackSize > 0 && local.LivePrices != null &&
                local.LivePrices.TryGetValue(lot.GoodsId, out var quote) && quote.PerUnit > 0 && MaxSale(lot) > 0)
                .ToList();
            int potentialSlots = freeSlots.Value + candidates.Sum(lot => ReleasableSlots(lot, MaxSale(lot)));
            long potentialCash = cash + candidates.Sum(lot => (long)MaxSale(lot) * local.LivePrices[lot.GoodsId].PerUnit);
            stockTarget = Buyable(potentialSlots, potentialCash, supplyRoom);

            bool needsSpace = (long)freeSlots.Value * budget.StackSize + supplyRoom < stockTarget;
            foreach (var lot in candidates.OrderByDescending(lot => needsSpace && ReleasableSlots(lot, MaxSale(lot)) > 0)
                .ThenBy(Cost).ThenBy(lot => lot.GoodsId, StringComparer.Ordinal))
            {
                if (Buyable(freeSlots, cash, supplyRoom) >= stockTarget) break;
                var balance = remaining[lot.GoodsId];
                int price = local.LivePrices[lot.GoodsId].PerUnit;
                int maxUnits = MaxSale(lot);
                long missingRoom = Math.Max(0, stockTarget - supplyRoom - (long)freeSlots.Value * budget.StackSize);
                int slotsNeeded = (int)((missingRoom + budget.StackSize - 1) / budget.StackSize);
                int slotsToFree = Math.Min(slotsNeeded, ReleasableSlots(lot, maxUnits));
                int unitsForSpace = slotsToFree > 0 ? balance.Units - (balance.OccupiedMainSlots - slotsToFree) * lot.StackSize : 0;
                long missingCash = Math.Max(0, (long)stockTarget * budget.Price - cash);
                int unitsForCash = (int)Math.Min(maxUnits, (missingCash + price - 1) / price);
                int units = Math.Max(unitsForCash, unitsForSpace);
                if (units <= 0) continue;

                var sale = new TradeRow(lot.GoodsId, local.MarketId, 0, units, lot.StackSize, 0, price, 0, 1,
                    units * price, null, SupplyPrerequisite: true);
                rows.Add(sale);
                earlySales.Add(lot.GoodsId);
                saleableUnits[lot.GoodsId] -= units;
                ProjectRow(sale, remaining, ref freeSlots, ref cash);
            }
        }

        int quantity = Buyable(freeSlots, cash, supplyRoom);
        if (quantity == budget.Deficit && budget.MainSupplyUnits is int mainUnits)
        {
            if (remaining.TryGetValue(budget.GoodsId, out var supplyCargo)) mainUnits = supplyCargo.MainUnits;
            long newSlots = (Math.Max(0, quantity - supplyRoom) + (long)budget.StackSize - 1) / budget.StackSize;
            int sameSlotCapacity = (int)Math.Min(int.MaxValue, supplyRoom + newSlots * budget.StackSize);
            int capacity = Math.Min(sameSlotCapacity, PurchaseLimit(freeSlots, cash, supplyRoom));
            quantity = FillSupplyStack(quantity, mainUnits, budget.StackSize, capacity);
        }
        bool canBuy = !hasLocalDelivery && quantity > 0 && quantity <= liveQuantity;
        rows.Add(new TradeRow(budget.GoodsId, local.MarketId, 0, quantity, budget.StackSize, budget.Usable,
            budget.Price, 0, 0, -quantity * budget.Price, null,
            Buy: new SupplyPurchase(budget.Destination, days, budget.Usable, budget.Target,
                Math.Max(0, budget.Deficit - quantity), canBuy, budget.Forecast), PurchaseRoom: supplyRoom));
    }
}
