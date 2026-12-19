using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Vagrus;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private TradePlanner.ProvisionBudget provisions;

    /**
        <summary>Creates the departure supply budget from consumption, journey estimates and current cargo capacity.</summary>
    */
    private TradePlanner.ProvisionBudget ReadProvisions(CargoSpace space, IReadOnlyList<TradePlanner.Contract> contracts,
        Dictionary<string, Goods> goodsById, IReadOnlyList<TradePlanner.CargoLot> cargo, IReadOnlyList<TradePlanner.Stop> stops)
    {
        string local = CurrentActionMarket();
        if (local == null) return default;
        var upcoming = route.UpcomingStopIndices(routeLoop).ToList();
        int next = upcoming.FindIndex(index => route[index] != local);
        if (next < 0) return default;
        string destination = route[upcoming[next]];
        var legs = ReadProvisionLegs(local, upcoming, next, stops);
        int? days = legs.Count > 0 ? legs[0].Nights : null;

        var supplies = cargo.Where(lot => lot.Supply).Select(lot => lot.GoodsId).ToHashSet();
        foreach (var entry in goodsById)
            if (entry.Value.IsSupply()) supplies.Add(entry.Key);
        long reserved = 0;
        foreach (var contract in contracts)
            foreach (var item in contract.Goods)
                if (supplies.Contains(item.GoodsId)) reserved += item.Units;
        int usable = (int)Math.Max(0, caravan.GetProperty(Prop.Supplies) - reserved);
        var forecast = TradePlanner.ForecastProvisions(legs, caravan.GetProperty(Prop.TotalConsumption));
        var products = CanBrowseMarket() ? caravan.curNode.products : null;
        for (int i = 0; products != null && i < products.Count; i++)
        {
            var product = products[i];
            var goods = product?.goods;
            if (goods == null || product.category != MarketCategory.Cargo || !goods.IsSupply()) continue;
            string id = goods.GetID();
            if (string.IsNullOrEmpty(id)) continue;
            goodsById.TryAdd(id, goods);
            space.PartialRoom.TryGetValue(id, out int partialRoom);
            space.MainUnits.TryGetValue(id, out int mainUnits);
            return new TradePlanner.ProvisionBudget(destination, days, usable, forecast.Target, id, goods.qtyPerSlot,
                Math.Max(0, product.qty), Math.Max(0, product.buyPrice), partialRoom, forecast, mainUnits);
        }
        return new TradePlanner.ProvisionBudget(destination, days, usable, forecast.Target, null, 0, 0, 0, 0, forecast);
    }

    /**
        <summary>Forecasts the route legs and known supply sources for the provision calculation.</summary>
    */
    private List<TradePlanner.ProvisionLeg> ReadProvisionLegs(string local, List<int> upcoming, int next,
        IReadOnlyList<TradePlanner.Stop> stops)
    {
        var legs = new List<TradePlanner.ProvisionLeg>();
        var distances = ReadLegDistances(upcoming, upcoming[next]);
        var observedMarkets = new HashSet<string> { local };
        int remainingToday = caravan.GetMove();
        int dailyMovement = caravan.GetMaxMove();
        long totalMovement = 0;
        int previousDays = 0;
        for (int i = next; i < upcoming.Count; i++)
        {
            if (!distances.TryGetValue(upcoming[i], out int? distance) || !distance.HasValue) break;
            totalMovement += distance.Value;
            var days = TradePlanner.EstimateTravelDays(totalMovement, remainingToday, dailyMovement);
            if (!days.HasValue) break;
            var stop = stops[i];
            // Repeated visits cannot use the same observed inventory without evidence of restocking.
            var stock = observedMarkets.Add(stop.MarketId) ? stop.Supplies.AtArrival(days.Value) : new TradePlanner.SupplyStock(0, null);
            legs.Add(new TradePlanner.ProvisionLeg(stop.MarketId, days.Value - previousDays, stock));
            previousDays = days.Value;
        }
        return legs;
    }

    private void AddCurrentStop(List<TradePlanner.Stop> stops, string market)
    {
        if (market == null) return;
        var livePrices = new Dictionary<string, TradePlanner.Price>();
        var products = CanBrowseMarket() ? caravan.curNode.products : null;
        for (int i = 0; products != null && i < products.Count; i++)
        {
            var product = products[i];
            if (product == null || product.category != MarketCategory.Cargo || product.sellPrice <= 0 ||
                !MarketUI.IsSellEnabled(product)) continue;
            string id = product.goods?.GetID();
            if (!string.IsNullOrEmpty(id)) livePrices.TryAdd(id, new TradePlanner.Price(product.sellPrice, 0));
        }
        if (stops.Count != 0 && stops[0].MarketId == market)
        {
            var prices = new Dictionary<string, TradePlanner.Price>(stops[0].Prices);
            foreach (var pair in livePrices) prices[pair.Key] = pair.Value;
            stops[0] = stops[0] with { Prices = prices, LivePrices = livePrices };
        }
        else stops.Insert(0, new TradePlanner.Stop(market, livePrices, livePrices));
    }

    private string FormatProvisionStatus()
    {
        if (provisions.Destination == null) return "";
        if (provisions.Days is not int days)
            return $"Supplies to {SettlementName(provisions.Destination)} · Travel time unknown · ";
        var forecast = provisions.Forecast;
        string detail = forecast.Through != provisions.Destination ? FormatSupplyRisk(forecast) :
            forecast.Risk == null ? $"{days}d + 1d reserve" : $"{days}d + 1d reserve · {FormatSupplyRisk(forecast)}";
        return $"Supplies to {SettlementName(forecast.Through)} {provisions.Usable}/{provisions.Target} ({detail}) · ";
    }

    private string FormatSupplyRisk(TradePlanner.ProvisionForecast forecast)
    {
        string market = SettlementName(forecast.Risk);
        var stock = forecast.RiskStock;
        if (!stock.Units.HasValue) return stock.Age is int oldAge ? $"{market} stock uncertain, seen {oldAge}d ago" :
            $"{market} stock unknown";
        if (stock.Age is not int age) return $"{market} stock not counted";
        string seen = age == 0 ? "seen today" : $"seen {age}d ago";
        return $"{market} last stock {stock.Units}, {seen}";
    }

    private void RenderSupplyPurchase(RectTransform row, TradePlanner.TradeRow trade, TradePlanner.SupplyPurchase buy)
    {
        var supplies = Goods.GetSupply();
        DrawTabulaGoods(row, supplies, "Supplies", supplies?.GetID() ?? trade.GoodsId);
        if (trade.Units > 0)
        {
            var button = LocalRowButton(row, "Buy supplies", buy.CanBuy ? () => BuyRouteSupplies(trade) : null);
            StackCell(button, buy.CanBuy ? Paper : Muted, null,
                $"Buy {MarketBrowse.StackLabel(trade.Units, trade.StackSize)}", $" ({trade.Units} units)");
        }
        else Cell(row, 1, "Supplies needed", Amber, 15);
        if (trade.Total < 0) Cell(row, 2, $"Est. −{FormatProjectedCash(-(long)trade.Total)}", Red, 14, topHalf: true);
        string detail = buy.Shortfall > 0 ? $"{buy.Shortfall} units still needed" :
            buy.CanBuy ? "Departure provisions" : "Complete the actions above first";
        Cell(row, 2, detail, buy.Shortfall > 0 ? Amber : Muted, 12, bottomHalf: true);
        Cell(row, 3, FormatProjectedCash(trade.TotalCash), Ink, 15);
        Cell(row, 4, SettlementName(trade.MarketId), Blue, 15, topHalf: true);
        var forecast = buy.Forecast;
        string route = forecast.Through != buy.Destination ? $"Through {SettlementName(forecast.Through)} · via {SettlementName(forecast.Risk)}" :
            $"To {SettlementName(buy.Destination)} · {buy.Days}d + 1d reserve";
        Cell(row, 4, route, Muted, 12, bottomHalf: true);
        DrawCargoChange(row, trade, topHalf: true);
        Cell(row, 5, $"Target {buy.Target} usable", Muted, 12, bottomHalf: true);
        FreeSlotsCell(row, trade.FreeMainSlots);
    }

    private void BuyRouteSupplies(TradePlanner.TradeRow trade)
    {
        if (!CanActAt(trade.MarketId) || TradeRefreshInProgress) return;
        nextTradeRefresh = 0;
        RefreshTradePlan();
        if (displayedTradeRows?.Exists(row => row.MarketId == trade.MarketId && row.GoodsId == trade.GoodsId &&
            row.Units == trade.Units && row.Buy is { CanBuy: true }) != true) return;
        var product = new MarketBrowse.Product(trade.GoodsId, "Supplies", provisions.Stock, trade.StackSize,
            provisions.Price, trade.Units, true);
        BeginDirectBuy(trade.MarketId, product, trade.Units);
    }
}
