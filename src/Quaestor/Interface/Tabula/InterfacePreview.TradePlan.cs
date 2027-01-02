using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Vagrus;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private const int TradeRowHeight = 48;
    private readonly HashSet<string> reportedInterfaceReadErrors = new();
    private TMP_Text tradeStatus;
    private RectTransform tradeRows;
    private ScrollRect tradeScroll;
    private List<TradePlanner.TradeRow> displayedTradeRows;
    private string displayedMarket;
    private int displayedDay;
    private int displayedCargoWidth;
    private float nextTradeRefresh;
    private readonly record struct MarketObservation(string GoodsId, int Day, int BuyPrice, int SellPrice, int Quantity);
    private readonly record struct CachedMarketHistory(bool NodePresent, bool HasMarket,
        MarketObservation[] Observations, TradePlanner.Stop Stop)
    {
        internal bool Matches(bool nodePresent, bool hasMarket, MarketObservation[] observations) =>
            NodePresent == nodePresent && HasMarket == hasMarket && Observations.SequenceEqual(observations);
    }
    private readonly Dictionary<string, CachedMarketHistory> circuitMarketHistory = new();
    private int circuitHistoryDay = -1;
    private string circuitHistorySettlement;

    /**
        <summary>Reads current campaign inputs on the game thread and updates the appropriate market, mission or trade page.</summary>
    */
    private void RefreshTradePlan()
    {
        // Check a finished worker immediately, with a fresh snapshot before publishing its rows.
        if (Time.unscaledTime < nextTradeRefresh &&
            (tradeTab != TradeTab.Tabula || circuitSearch is not { IsCompleted: true })) return;
        nextTradeRefresh = Time.unscaledTime + 1;
        try
        {
            RefreshTradeTabs();
            if (tradeTab == TradeTab.Conciliator)
            {
                RefreshConciliator();
                return;
            }
            if (tradeTab == TradeTab.Missions)
            {
                RefreshMissions();
                return;
            }
            var space = ReadCargoSpace();
            int cash = caravan.GetMoney();
            var livePrices = new Dictionary<string, TradePlanner.Price>();
            var localProducts = CanBrowseMarket() && tradeTab != TradeTab.FactionMissions
                ? ReadMarketProducts(cash, space, livePrices) : null;
            if (tradeTab != TradeTab.Tabula)
            {
                PauseCircuitSearch();
                if (tradeTab == TradeTab.FactionMissions) RefreshLocalOffers(space: space);
                else RefreshMarketBrowse(ReadUpcomingMarkets(out _), ReadMarketTravel(), localProducts, space);
                return;
            }

            var cargo = ReadCaravanCargo(space, out var goods);
            var stops = ReadUpcomingMarkets(out int marketsWithPrices, includeStock: true);
            var contracts = ReadDeliveryContracts(goods, out var factions);
            int day = Calendar.Instance?.DayStamp ?? -1;
            int marketCount = stops.Select(stop => stop.MarketId).Distinct().Count();
            provisions = ReadProvisions(space, contracts, goods, cargo, stops, localProducts);
            string local = CurrentActionMarket();
            CloseCircuit(stops, local);
            AddCurrentStop(stops, local, livePrices);
            if (local != null) stops[0] = stops[0] with
            {
                Stock = localProducts?.ToDictionary(product => product.Id),
                Days = 0,
                Movement = 0
            };
            var routeDays = stops.GroupBy(stop => stop.MarketId).ToDictionary(group => group.Key, group => group.First().Days);
            var offers = ReadCircuitOffers(factions, routeDays, space);
            UpdateTradeVisit();
            var input = space.Free is int free ? new TradePlanner.CircuitInput(cargo, stops, free, cash, contracts,
                offers, day, provisions, MarketTweak.GenerateMarketAfterDays,
                visitPurchases.ToDictionary(item => item.Key, item => new TradePlanner.PurchaseReceipt(item.Value.UnitCost, item.Value.Remaining)),
                new Dictionary<string, decimal>(visitSales)) : null;
            var recommendations = GetCircuitRows(input, cargo, stops, space.Free, cash, contracts, day, out var result, out int offRoute);
            if (result != TabulaResult.Ready)
            {
                SetTabulaResult(result);
                return;
            }
            foreach (var recommendation in recommendations)
                if (recommendation.GoodsId is string id && !goods.ContainsKey(id) && Goods.FindByUID(id) is { } item)
                    goods.Add(id, item);
            string status;
            string scope = routeLoop ? "loop markets" : "pending markets";
            if (marketCount == 0) status = $"No {scope} in Cursus.";
            else if (recommendations.Count == 0) status = "No sales or scheduled turn-ins for the current cargo and route.";
            else
                status = $"Estimated proceeds · {marketsWithPrices}/{marketCount} {scope} priced · " +
                    $"{contracts.Count - offRoute} faction deliveries on route";
            if (offRoute > 0) status += $" · Cargo reserved for {offRoute} off-route";
            int missionCount = recommendations.Count(row => row.Accept.HasValue);
            if (missionCount > 0) status += $" · {missionCount} local mission(s) recommended";
            status = FormatProvisionStatus() + status;
            SetTabulaResult(TabulaResult.Ready);
            RenderTradeRows(recommendations, goods, factions, status);
            PublishCircuitDiagnostics();
            tabulaCalculationShownAt = 0;
        }
        catch (Exception error)
        {
            provisions = default;
            ReportInterfaceReadError("cargo or itinerary", error);
            if (tradeTab == TradeTab.Tabula)
            {
                ForgetCircuit();
                SetTabulaResult(TabulaResult.Unavailable);
            }
        }
    }

    private List<TradePlanner.CargoLot> ReadCaravanCargo(CargoSpace space, out Dictionary<string, Goods> goodsById)
    {
        goodsById = new Dictionary<string, Goods>();
        var cargo = caravan.cargo;
        var quantities = new Dictionary<string, int>();
        var slots = cargo?._slots;
        if (slots != null)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                var goods = slot?.Goods;
                if (goods == null || slot.IsStash || slot.Quantity <= 0) continue;
                string id = goods.GetID();
                if (string.IsNullOrEmpty(id)) continue;
                goodsById[id] = goods;
                quantities.TryGetValue(id, out int previous);
                quantities[id] = previous + slot.Quantity;
            }
        }

        var result = new List<TradePlanner.CargoLot>();
        foreach (var (id, quantity) in quantities)
        {
            space.OccupiedByGoods.TryGetValue(id, out int occupied);
            space.MainUnits.TryGetValue(id, out int mainUnits);
            var goods = goodsById[id];
            result.Add(new TradePlanner.CargoLot(id, quantity, goods.qtyPerSlot, occupied, goods.IsSupply(), mainUnits));
        }
        return result.OrderBy(lot => lot.GoodsId, StringComparer.Ordinal).ToList();
    }

    /**
        <summary>Builds managed snapshots of current and historical route markets, checking that cached observations still match.</summary>
    */
    private List<TradePlanner.Stop> ReadUpcomingMarkets(out int marketsWithPrices, bool includeStock = false)
    {
        int day = Calendar.Instance?.DayStamp ?? -1;
        string supplyId = Goods.GetSupply()?.GetID();
        string local = CurrentActionMarket();
        if (includeStock && (circuitHistoryDay != day || circuitHistorySettlement != local))
        {
            circuitMarketHistory.Clear();
            circuitHistoryDay = day;
            circuitHistorySettlement = local;
        }
        var catalog = new Dictionary<string, TradePlanner.Stop>();
        var stops = new List<TradePlanner.Stop>();
        marketsWithPrices = 0;
        var pricedMarkets = new HashSet<string>();
        var upcoming = route.UpcomingStopIndices(routeLoop).ToList();
        var distances = includeStock && upcoming.Count > 0 ? ReadLegDistances(upcoming, upcoming[0]) : null;
        long? movement = 0;
        foreach (int i in upcoming)
        {
            string uid = route[i];
            if (!catalog.TryGetValue(uid, out var stop))
            {
                try
                {
                    var node = Node.FindByUID(uid);
                    // Read saved observations. Querying the live market can generate or reprice its offers.
                    bool hasMarket = node != null && node.HasLocalMarket() && node.IsMarketEnabled();
                    var observations = ReadMarketObservations(node, hasMarket, day);
                    // A market observation may change in place without advancing the campaign day.
                    // Only reuse the derived stock forecast when all saved observations still match.
                    if (includeStock && circuitMarketHistory.TryGetValue(uid, out var cached) &&
                        cached.Matches(node != null, hasMarket, observations))
                        stop = cached.Stop;
                    else
                    {
                        stop = BuildMarketHistory(uid, node, hasMarket, observations, supplyId, day, local, includeStock);
                        if (includeStock)
                            circuitMarketHistory[uid] = new CachedMarketHistory(node != null, hasMarket, observations, stop);
                    }
                }
                catch (Exception error)
                {
                    if (includeStock) circuitMarketHistory.Remove(uid);
                    stop = new TradePlanner.Stop(uid, new Dictionary<string, TradePlanner.Price>(),
                        Stock: new Dictionary<string, MarketBrowse.Product>());
                    ReportInterfaceReadError(uid, error);
                }
                catalog.Add(uid, stop);
            }
            if (pricedMarkets.Add(uid) && stop.Prices.Values.Any(price => price.PerUnit > 0)) marketsWithPrices++;
            if (distances != null)
            {
                movement += distances.GetValueOrDefault(i);
                stop = stop with
                {
                    Movement = movement,
                    Days = movement is long mp ?
                    TradePlanner.EstimateTravelDays(mp, caravan.GetMove(), caravan.GetMaxMove()) : null
                };
            }
            stops.Add(stop);
        }
        return stops;
    }

    private static MarketObservation[] ReadMarketObservations(Node node, bool hasMarket, int day)
    {
        var history = hasMarket ? node.lastMarketList : null;
        if (history == null) return Array.Empty<MarketObservation>();
        var observations = new List<MarketObservation>(history.Count);
        for (int i = 0; i < history.Count; i++)
        {
            var price = history[i];
            if (price == null || price.category != MarketCategory.Cargo) continue;
            string id = price.uid;
            int stamp = price.daystamp;
            if (string.IsNullOrEmpty(id) || stamp <= 0 || stamp > day) continue;
            observations.Add(new MarketObservation(id, stamp, price.buyPrice, price.sellPrice, price.qty));
        }
        return observations.ToArray();
    }

    private TradePlanner.Stop BuildMarketHistory(string uid, Node node, bool hasMarket, MarketObservation[] observations,
        string supplyId, int day, string local, bool includeStock)
    {
        var prices = new Dictionary<string, TradePlanner.Price>();
        var stock = new Dictionary<string, MarketBrowse.Product>();
        TradePlanner.SupplyStock supplies = node != null && !hasMarket ? new(0, null) : default;
        foreach (var price in observations)
        {
            int age = day - price.Day;
            if (price.GoodsId == supplyId && (!supplies.Age.HasValue || age < supplies.Age))
            {
                int? units = price.Quantity == 0 || (price.Quantity > 0 && price.BuyPrice > 0) ? price.Quantity : null;
                supplies = new TradePlanner.SupplyStock(units, age);
            }
            if (prices.TryGetValue(price.GoodsId, out var old) && age >= old.Age) continue;
            prices[price.GoodsId] = new TradePlanner.Price(price.SellPrice, age);
            stock.Remove(price.GoodsId);
            if (includeStock && price.BuyPrice > 0 && price.GoodsId != supplyId &&
                Goods.FindByUID(price.GoodsId) is { } good && !good.IsSupply() && good.qtyPerSlot > 0)
                stock[price.GoodsId] = new MarketBrowse.Product(price.GoodsId, good.GetName(), price.Quantity,
                    good.qtyPerSlot, price.BuyPrice, 0, false, age,
                    uid != local ? ReadReplenishmentFloor(node, good, day) : 0);
        }
        return new TradePlanner.Stop(uid, prices, Supplies: supplies, Stock: stock);
    }
    private int ReadReplenishmentFloor(Node node, Goods good, int day)
    {
        try
        {
            var source = good.GetSourceLevelCategory(node);
            if (source is not (SourceLevelCategory.MainSource or SourceLevelCategory.Surplus or
                SourceLevelCategory.SelfSufficient) || good.IsContraband()) return 0;
            // Ask for the ordinary local minimum in simulation mode, without temporary market conditions.
            var conditions = new Il2CppSystem.Collections.Generic.List<ConditionEntry>();
            return MarketTweak.GetLocalQtyGoods(node, good.GetID(), day, false, conditions, conditions, source,
                node.GetSettlementType(false), good.GetWareRarity(), false, true, 1);
        }
        catch (Exception error)
        {
            ReportInterfaceReadError($"stock forecast for {node.GetUID()}", error);
            return 0;
        }
    }

    private void CloseCircuit(List<TradePlanner.Stop> stops, string local)
    {
        if (!routeLoop || local == null || stops.Count < 2 || stops[0].MarketId != local) return;
        var first = stops[0];
        var last = stops[^1];
        if (last.MarketId == local) return;
        long? movement = null;
        if (last.Movement is long mp)
        {
            if (!missionLegCosts.TryGetValue((last.MarketId, local), out var leg))
            {
                try
                {
                    int? distance = Node.FindByUID(last.MarketId)?.GetDistanceDynamic(caravan.curNode);
                    leg = distance is > 0 and < int.MaxValue ? distance : null;
                }
                catch (Exception error) { ReportInterfaceReadError($"circuit return to {local}", error); }
                missionLegCosts[(last.MarketId, local)] = leg;
            }
            movement = mp + leg;
        }
        stops.Add(first with
        {
            Stock = null,
            Movement = movement,
            Days = movement is long total
            ? TradePlanner.EstimateTravelDays(total, caravan.GetMove(), caravan.GetMaxMove()) : null
        });
    }

    private void ReportInterfaceReadError(string source, Exception error)
    {
        if (reportedInterfaceReadErrors.Add(source))
            log.LogWarning($"QUAESTOR_INTERFACE could not read {source}: {error}");
    }

    /**
        <summary>Copies active delivery commitments and cargo reservations for the itinerary planner.</summary>
    */
    private List<TradePlanner.Contract> ReadDeliveryContracts(Dictionary<string, Goods> goodsById,
        out Dictionary<string, Faction> factions)
    {
        factions = new Dictionary<string, Faction>();
        var result = new List<TradePlanner.Contract>();
        var tasks = caravan.taskHolder?.instances;
        if (tasks == null) return result;
        string local = CurrentActionMarket();
        for (int i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i];
            if (task == null || task.faction == null || !task.IsTradeTask() ||
                task.status is not (TaskStatus.Assigned or TaskStatus.PrepReady or TaskStatus.Ready)) continue;
            var lines = task.goodsList;
            if (lines == null || lines.Count == 0) continue;
            var requirements = new Dictionary<string, TradePlanner.Requirement>();
            for (int j = 0; j < lines.Count; j++)
            {
                var line = lines[j];
                if (line == null || line.qty <= 0) continue;
                var goods = line.goods;
                string id = goods?.GetID();
                if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("An active delivery has an unknown cargo requirement.");
                goodsById.TryAdd(id, goods);
                requirements.TryGetValue(id, out var previous);
                requirements[id] = new TradePlanner.Requirement(id, checked(previous.Units + line.qty), goods.qtyPerSlot);
            }
            if (requirements.Count == 0) continue;
            var faction = task.faction;
            string factionName = faction.GetName();
            string factionId = faction.GetUID();
            if (!string.IsNullOrEmpty(factionId)) factions.TryAdd(factionId, faction);
            string destination = task.destNode?.GetUID() ?? "";
            result.Add(new TradePlanner.Contract(factionName, destination, task.GetExpireDaysStamp(),
                task.payment, (task.itemList?.Count ?? 0) > 0, requirements.Values.ToList(), factionId, task.Pointer,
                destination != local || task.CanTurnIn()));
        }
        return result;
    }

    private void RenderTradeRows(List<TradePlanner.TradeRow> sales, Dictionary<string, Goods> goods,
        Dictionary<string, Faction> factions, string status)
    {
        if (tradeStatus.text != status) tradeStatus.text = status;
        string currentMarket = caravan.InSettlement() ? caravan.curNode?.GetUID() : null;
        int day = Calendar.Instance?.DayStamp ?? -1;
        int cargoWidth = Mathf.RoundToInt(tradeRows.rect.width * (Columns[6] - Columns[5]));
        int materialsPerLine = MissionMaterialsThatFit(cargoWidth);
        // Reuse the rows during idle refreshes, including their loaded icons and scroll position.
        if (displayedTradeRows != null && displayedMarket == currentMarket && displayedDay == day &&
            displayedCargoWidth == cargoWidth && displayedTradeRows.Count == sales.Count &&
            displayedTradeRows.Zip(sales, SameTradeRow).All(equal => equal)) return;
        bool fromTop = resetTradeScroll || displayedTradeRows == null || displayedMarket != currentMarket ||
            displayedDay != day || tradeRows.anchoredPosition.y <= 0;
        float scrollPosition = fromTop ? 1 : tradeScroll.verticalNormalizedPosition;
        displayedTradeRows = null;
        for (int i = tradeRows.childCount - 1; i >= 0; i--)
        {
            var child = tradeRows.GetChild(i).gameObject;
            child.SetActive(false);
            UnityEngine.Object.Destroy(child);
        }
        int offset = 0;
        for (int i = 0; i < sales.Count; i++)
        {
            var sale = sales[i];
            var row = OutlinedRow(tradeRows, sale.Accept.HasValue ? "Faction mission" :
                sale.TurnIn.HasValue ? "Faction delivery" : "Sale recommendation");
            int height = sale.Accept is { } accept ? MissionRowHeight(accept.Cargo.Count, materialsPerLine) : TradeRowHeight;
            Place(row, 0, 1, 1, 1, 0, -offset - height + 2, 0, -offset);
            offset += height;
            if (sale.Accept is { } mission)
            {
                RenderMissionRow(row, sale, mission, factions, materialsPerLine);
                continue;
            }
            if (sale.Buy is { } purchase)
            {
                RenderSupplyPurchase(row, sale, purchase);
                continue;
            }
            if (sale.Purchase is { } tradePurchase)
            {
                RenderTradePurchase(row, sale, tradePurchase);
                continue;
            }
            goods.TryGetValue(sale.GoodsId, out var ware);
            string name = ware?.GetName() ?? sale.GoodsId;
            DrawTabulaGoods(row, ware, name, sale.GoodsId);
            string action = "Sell";
            var actionColor = Teal;
            Faction faction = null;
            if (sale.TurnIn is { } contractDelivery)
            {
                action = contractDelivery.FirstRow
                    ? contractDelivery.Projected ? "Planned turn-in" : "Turn in"
                    : "Included ·";
                actionColor = contractDelivery.FirstRow ? Blue : Muted;
                if (contractDelivery.FirstRow && contractDelivery.FactionId != null)
                    factions.TryGetValue(contractDelivery.FactionId, out faction);
            }
            bool local = sale.StopIndex == 0 && sale.MarketId == currentMarket;
            bool clickable = false;
            if (local && sale.TurnIn is { FirstRow: true, Pending: null, Projected: false } deliveryAction)
            {
                LocalRowButton(row, "Turn In", () => ClickLocalDelivery(sale.MarketId, deliveryAction.Instance));
                action = "Turn in";
                clickable = true;
            }
            else if (local && sale.TurnIn == null && CanSellCircuitRow(sale))
            {
                LocalRowButton(row, "Sell", () => ClickLocalSale(sale, name));
                clickable = true;
            }
            if (clickable) actionColor = Paper;
            else if (local && sale.TurnIn == null) actionColor = Muted;
            if (sale.StackSize > 0)
                StackCell(row, 1, actionColor, faction, $"{action} {sale.Units} units ({StackCount(sale.Units, sale.StackSize)}", ")");
            else StackCell(row, 1, actionColor, faction, $"{action} {sale.Units} units");
            if (sale.TurnIn?.Pending != null)
                Cell(row, 2, sale.TurnIn.Value.Pending, Amber, 14);
            else if (sale.Total > 0)
                PriceCell(row, sale);
            // int.MaxValue asks the native formatter to use the current treasury.
            Cell(row, 3, FormatProjectedCash(sale.TotalCash), Ink, 15);
            if (sale.TurnIn is { } delivery)
            {
                RenderDeliveryMarket(row, sale.MarketId, delivery, day, local);
            }
            else
            {
                Cell(row, 4, SettlementName(sale.MarketId), local ? Blue : Ink, 15, topHalf: true);
                string age = sale.Age == 0 ? "Seen today" : $"Seen {sale.Age}d ago";
                if (!local && sale.PriceAgeOnArrival is int arrivalAge && arrivalAge > sale.Age)
                    age = $"Price ~{arrivalAge}d old on arrival";
                string detail = sale.PurchaseMarket is { } origin
                    ? $"From {SettlementName(origin)}"
                    : age;
                Cell(row, 4, sale.SupplyPrerequisite ? "For departure supplies" : detail, Muted, 12, bottomHalf: true);
            }
            DrawCargoChange(row, sale);
            FreeSlotsCell(row, sale.FreeMainSlots);
        }
        tradeRows.sizeDelta = new Vector2(0, offset);
        // A short or empty list has no usable normalized position to restore after it grows.
        if (fromTop) ScrollToTop(tradeScroll);
        else tradeScroll.verticalNormalizedPosition = scrollPosition;
        displayedTradeRows = sales;
        displayedMarket = currentMarket;
        displayedDay = day;
        displayedCargoWidth = cargoWidth;
    }

    private void RenderDeliveryMarket(RectTransform row, string market, TradePlanner.Delivery delivery, int day, bool local)
    {
        string title = SettlementName(market);
        Cell(row, 4, title, local ? Blue : Ink, 15, topHalf: delivery.FirstRow);
        if (!delivery.FirstRow) return;

        string detail = string.IsNullOrWhiteSpace(delivery.FactionName) ? "Faction" : delivery.FactionName;
        var color = Muted;
        if (day > 0 && delivery.Deadline > 0)
        {
            int remainingDays = delivery.Deadline - day;
            string deadline = remainingDays < 0 ? "past due" :
                remainingDays == 0 ? "due today" : $"due in {remainingDays}d";
            detail += $" · {deadline}";
            if (remainingDays <= 0) color = Amber;
        }
        Cell(row, 4, detail, color, 13, bottomHalf: true);
    }

    private static bool SameTradeRow(TradePlanner.TradeRow previous, TradePlanner.TradeRow current)
    {
        if (previous.Accept is not { } oldMission || current.Accept is not { } newMission) return previous == current;
        return (previous with { Accept = oldMission with { Cargo = newMission.Cargo } }) == current &&
            oldMission.Cargo.SequenceEqual(newMission.Cargo);
    }

    private void DrawCargoChange(RectTransform row, TradePlanner.TradeRow trade, bool topHalf = false)
    {
        const int cargoColumn = 5;
        var color = trade.After.CompareTo(trade.Before) switch
        {
            > 0 => Green,
            < 0 => Red,
            _ => Blue
        };
        if (trade.StackSize <= 0)
        {
            Cell(row, cargoColumn, $"{trade.Before} › {trade.After}", color, topHalf: topHalf);
            return;
        }

        var cell = Rect("Cargo change", row);
        Place(cell, Columns[cargoColumn], topHalf ? .5f : 0f, Columns[cargoColumn + 1], 1, 10, 0, -6, 0);
        StackCellContents(cell, color, null, new[]
        {
            $"<color=#215286>{Cargo(trade.Before, trade.StackSize)}</color>",
            $"<color=#215286>)</color>  ›  {Cargo(trade.After, trade.StackSize)}",
            ")"
        }, $"{trade.Before} › {trade.After}");
    }

    private void DrawTabulaGoods(RectTransform row, Goods goods, string name, string id)
    {
        var iconArea = Rect("Goods icon area", row);
        Place(iconArea, 0, .5f, 0, .5f, 4, -15, 34, 15);
        var icon = Rect("Goods artwork", iconArea).gameObject.AddComponent<RawImage>();
        LoadGoodsIcon(goods, icon, name, id, 26);
        Cell(row, 0, name, Ink, 17, 40);
    }

    private void LoadGoodsIcon(Goods ware, RawImage icon, string name, string id, float size)
    {
        icon.enabled = false;
        icon.raycastTarget = false;
        try
        {
            var catalogGood = Goods.FindByName(name);
            var loader = catalogGood != null && catalogGood.GetID() == id
                ? catalogGood.IconLoader : (ware ?? Goods.FindByUID(id))?.IconLoader;
            LoadCampaignIcon(loader?.AssetKey, icon, size);
        }
        catch (Exception error) { ReportInterfaceReadError($"icon {id}", error); }
    }
}
