using System;
using System.Collections.Generic;
using HarmonyLib;
using Vagrus;

namespace VagrusQuaestor;

public sealed partial class TradeDiagnostics
{
    private static object RangeData(MinMax range) =>
        range == null ? null : new { range.isInt, range.iMin, range.iMax, range.fMin, range.fMax };

    private static object ProductData(MarketProduct product) => product == null ? null : new
    {
        goods = product.goods?.GetID(),
        equipment = product.equipment?.GetID(),
        name = product.goods?.GetName() ?? product.equipment?.GetName(),
        category = product.category.ToString(),
        stockRaw = product.qty,
        product.buyPrice,
        product.sellPrice,
        product.normalizedPrice,
        product.restockCarry,
        stockRange = RangeData(product.defQtyRange),
        marketRange = RangeData(product.defMarketRange),
        faction = product.faction?.GetUID(),
        directionFlag = product.buy,
        product.offerTier,
        stackSize = product.goods?.qtyPerSlot
    };

    /**
        <summary>Copies delivery metadata and goods into a managed diagnostic record.</summary>
    */
    private static object TaskData(TaskInstance task)
    {
        if (task == null) return null;
        var goods = new List<object>();
        if (task.goodsList != null)
            for (int index = 0; index < task.goodsList.Count; index++)
            {
                var line = task.goodsList[index];
                if (line != null) goods.Add(new { goods = line.goods?.GetID(), line.qty });
            }
        return new
        {
            id = task.GetUID(),
            title = task.title,
            type = task.GetTaskType().ToString(),
            status = task.status.ToString(),
            source = task.sourceNode?.GetUID(),
            destination = task.destNode?.GetUID(),
            task.payment,
            task.factionReputation,
            faction = task.faction?.GetUID(),
            task.level,
            taken = task.GetTakeDaysStamp(),
            deadline = task.GetExpireDaysStamp(),
            goods
        };
    }

    /**
        <summary>Captures campaign and eligible task state at the named native event boundary.</summary>
    */
    private void Boundary(string phase, Caravan caravan = null)
    {
        Observe(phase, () =>
        {
            caravan ??= CaravanNow;
            CaptureCaravan(phase, caravan);
        });
        Observe(phase + ".tasks", () =>
        {
            caravan ??= CaravanNow;
            var tasks = caravan?.taskHolder?.instances;
            if (tasks == null) return;
            string currentNode = caravan.curNode?.GetUID();
            for (int index = 0; index < tasks.Count; index++)
            {
                var task = Read("task.slot", () => tasks[index], $"index={index}");
                if (task == null) continue;
                Read<object>("task.snapshot", () =>
                {
                    if (task.IsTradeTask() && (task.status is TaskStatus.Assigned or TaskStatus.PrepReady or TaskStatus.Ready ||
                        (task.status == TaskStatus.Generated && currentNode != null && task.sourceNode?.GetUID() == currentNode)))
                        RecordChanged("task", task.GetUID() ?? string.Empty, TaskData(task));
                    return null;
                }, $"index={index}");
            }
        });
        if (phase == "nextDay") Observe("health", () => ReportHealth(phase));
    }

    /**
        <summary>Uses limited stored state during a trade callback, avoiding property recomputation while the native UI is inconsistent.</summary>
    */
    private void CaptureCaravan(string phase, Caravan caravan, int? operationId = null)
    {
        if (caravan == null) return;
        var cargo = caravan.cargo;
        // Trade callbacks are inside the game's UI refresh sequence. Read only wallet and stored slot state there.
        bool tradeBoundary = operationId.HasValue;
        Record("caravan", new
        {
            phase,
            operationId,
            settlement = caravan.insettlement,
            location = caravan.curNode?.GetName(false, false),
            money = caravan.GetMoney(),
            supplies = ReadProperty(caravan, Prop.Supplies, tradeBoundary),
            consumption = ReadProperty(caravan, Prop.TotalConsumption, tradeBoundary),
            upkeep = ReadProperty(caravan, Prop.TotalUpkeep, tradeBoundary),
            morale = ReadProperty(caravan, Prop.Morale, tradeBoundary),
            obedience = ReadProperty(caravan, Prop.Obedience, tradeBoundary),
            vigor = ReadProperty(caravan, Prop.Vigor, tradeBoundary),
            nutrition = ReadProperty(caravan, Prop.Nutrition, tradeBoundary),
            move = tradeBoundary ? null : (int?)caravan.GetMove(),
            maxMove = tradeBoundary ? null : (int?)caravan.GetMaxMove(),
            march = tradeBoundary ? null : (int?)caravan.GetMarch(),
            maxMarch = tradeBoundary ? null : (int?)caravan.GetMaxMarch(),
            knownWeightCapacity = cargo?.LastKnownWeightCapacity,
            mainSlots = cargo?.MainSlotCount,
            weightPerSlot = cargo?.WeightPerSlot,
            viewModelDirty = cargo?._viewModelDirty,
            viewModelNeedsRebuild = cargo?._viewModelNeedsRebuild
        });
        CaptureSlots(phase, operationId, cargo);
    }

    private int? ReadProperty(Caravan caravan, Prop property, bool skip) =>
        skip ? null : Read("caravan.property", () => (int?)caravan.GetProperty(property, true), property.ToString());

    /**
        <summary>Copies stable cargo view models when available and falls back to native raw slots otherwise.</summary>
    */
    private void CaptureSlots(string phase, int? operationId, Cargo cargo)
    {
        if (cargo == null) return;
        var cargoSlots = new List<object>();
        var view = !cargo._viewModelDirty && !cargo._viewModelNeedsRebuild ? cargo._slotViewModels : null;
        if (view == null || view.Count == 0)
        {
            var rawSlots = cargo._slots;
            if (rawSlots == null) return;
            for (int index = 0; index < rawSlots.Count; index++)
            {
                var data = Read("cargo.rawSlot", () =>
                {
                    var slot = rawSlots[index];
                    return new { index, goods = slot?.Goods?.GetID(), quantity = slot?.Quantity, stash = slot?.IsStash };
                }, $"phase={phase} index={index}");
                if (data != null) cargoSlots.Add(data);
            }
            Record("cargo", new { phase, operationId, source = "raw", slots = cargoSlots });
            return;
        }
        for (int index = 0; index < view.Count; index++)
        {
            var data = Read("cargo.viewSlot", () =>
            {
                var slot = view[index];
                return new
                {
                    index,
                    goods = slot?.Goods?.GetID(),
                    name = slot?.Goods?.GetName(),
                    quantity = slot?.Quantity,
                    stackSize = slot?.Goods?.qtyPerSlot,
                    type = slot?.Type.ToString()
                };
            }, $"phase={phase} index={index}");
            if (data != null) cargoSlots.Add(data);
        }
        Record("cargo", new { phase, operationId, source = "cachedView", slots = cargoSlots });
    }

    /**
        <summary>Records the campaign load snapshot before optional market history is examined.</summary>
    */
    private static void BeforeLoad([HarmonyArgument(0)] SaveData save) => active.LoadBoundary(save, false);
    private static void BeforeLoadWithMarkets([HarmonyArgument(0)] SaveData save) => active.LoadBoundary(save, true);
    private static void AfterLoad()
    {
        active.Boundary("load.after");
        if (active.traceMarketRefresh) active.Observe("market.settings", () => active.Record("marketSettings", new
        {
            generateAfterDays = MarketTweak.GenerateMarketAfterDays,
            refreshQtyRate = MarketTweak.RefreshQtyRate,
            suppliesRestockRate = MarketTweak.RestockRateAmple
        }));
        active.Observe("health", () => active.ReportHealth("load.after"));
    }

    private void LoadBoundary(SaveData save, bool includeMarkets)
    {
        Observe("load", () =>
        {
            lastSnapshots.Clear();
            pricingEntries.Clear();
            pricingLimitReported = false;
            Record("load", new { phase = "before", savedDayStamp = save?.daystamp, savedNode = save?.node });
        });
        if (save == null) return;
        if (includeMarkets) Observe("load.markets", () => CaptureSavedMarkets(save));
    }

    private void CaptureSavedMarkets(SaveData save)
    {
        var markets = save.settlementMarkets;
        if (markets != null)
            for (int marketIndex = 0; marketIndex < markets.Count; marketIndex++)
            {
                var market = Read("save.market", () => markets[marketIndex], $"index={marketIndex}");
                var marketProducts = Read("save.market.products", () => market?.products, $"index={marketIndex}");
                if (marketProducts == null) continue;
                var products = new List<object>();
                for (int productIndex = 0; productIndex < marketProducts.Count; productIndex++)
                {
                    var data = Read<object>("save.market.product", () =>
                    {
                        var product = marketProducts[productIndex];
                        return product == null ? null : new
                        {
                            product.goods,
                            product.equipment,
                            category = product.category.ToString(),
                            stockRaw = product.qty,
                            product.buyPrice,
                            product.sellPrice,
                            product.normalizedPrice,
                            product.restockCarry,
                            stockRange = RangeData(product.defQtyRange),
                            marketRange = RangeData(product.defMarketRange),
                            product.faction,
                            directionFlag = product.buy,
                            product.offerTier
                        };
                    }, $"marketIndex={marketIndex} productIndex={productIndex}");
                    if (data != null) products.Add(data);
                }
                Record("savedMarket", new { marketNode = market.node, products });
            }

        var nodes = save.nodes;
        if (nodes == null) return;
        for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
        {
            var data = Read("save.history", () => SavedHistory(nodes[nodeIndex]), $"nodeIndex={nodeIndex}");
            if (data != null) Record("savedHistory", data);
        }
    }

    private object SavedHistory(NodeSave node)
    {
        if (node == null) return null;
        var savedLatest = node.lastMarketList;
        var savedHistory = node.marketHistoryList;
        if ((savedLatest?.Count ?? 0) == 0 && (savedHistory?.Count ?? 0) == 0) return null;
        var latest = new List<object>();
        var history = new List<object>();
        for (int index = 0; index < (savedLatest?.Count ?? 0); index++)
        {
            var entry = savedLatest[index];
            if (entry != null)
                latest.Add(new { entry.uid, entry.daystamp, entry.buyPrice, entry.sellPrice, entry.qty, category = entry.category.ToString() });
        }
        for (int index = 0; index < (savedHistory?.Count ?? 0); index++)
        {
            var entry = savedHistory[index];
            if (entry != null)
                history.Add(new { entry.uid, entry.daystamp, entry.buyPrice, entry.sellPrice, entry.qty, category = entry.category.ToString() });
        }
        return new
        {
            marketNode = node.node,
            node.visited,
            node.lastKnownMarketPriceDay,
            node.marketGenerateDay,
            node.marketRefreshDay,
            latest,
            history
        };
    }
}
