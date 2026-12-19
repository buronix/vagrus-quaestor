using System;
using System.Collections.Generic;
using HarmonyLib;
using System.Threading;
using Vagrus;
using Vagrus.UI;

namespace VagrusQuaestor;

public sealed partial class TradeDiagnostics
{
    /**
        <summary>Captures the visible market rows and native mode at a stable market UI boundary.</summary>
    */
    private static void AfterMarketRebuild(MarketUI __instance) => active.MarketRows("market.rebuild", __instance);
    private static void AfterMarketRefresh(MarketUI __instance) => active.MarketRows("market.refresh", __instance);
    private static void AfterMarketCargo(MarketUI __instance)
    {
        active.MarketRows("market.cargo", __instance);
        active.Boundary("market.cargo");
    }

    private void MarketRows(string phase, MarketUI ui) =>
        Observe(phase, () =>
        {
            var caravan = CaravanNow;
            if (caravan?.curNode == null || ui == null) return;
            var marketRows = ui.MarketRows;
            if (marketRows == null) return;
            var rows = new List<object>();
            for (int index = 0; index < marketRows.Count; index++)
            {
                var data = Read("market.row", () => RowData(marketRows[index]?.TryCast<MarketRowData>()),
                    $"phase={phase} index={index}");
                if (data != null) rows.Add(data);
            }
            RecordChanged("marketRows", caravan.curNode.GetUID(), new
            { marketNode = caravan.curNode.GetUID(), category = ui.category.ToString(), rowCount = marketRows.Count, mode = ModeData(ui), rows });
        });

    private static object RowData(MarketRowData row) => row?.product == null ? null : new
    {
        buyDisplay = row.buyPrice,
        sellDisplay = row.sellPrice,
        row.buyEnabled,
        row.sellEnabled,
        product = ProductData(row.product)
    };

    private static object ModeData(MarketUI ui) => ui == null ? null : new
    {
        stackMode = MarketUI.massTrade,
        buttonSelected = ui.btnMarketMass?.selected,
        selectorMassSelected = MarketQtyUI.massSelected
    };

    private static void BeforeStackToggle(MarketUI __instance) =>
        active.Observe("market.toggle.before", () => active.Record("marketMode", new { phase = "toggle.before", mode = ModeData(__instance) }));

    private static void AfterStackToggle(MarketUI __instance)
    {
        active.Observe("market.toggle.after", () => active.Record("marketMode", new { phase = "toggle.after", mode = ModeData(__instance) }));
        active.MarketRows("market.toggle.after", __instance);
    }

    private static void AfterMarketGeneration(Node __instance, [HarmonyArgument(0)] int requestedDay) =>
        active.Observe("market.generate", () => active.Record("marketGeneration", new
        {
            marketNode = __instance.GetUID(),
            requestedDay = requestedDay,
            generated = __instance.GetMarketGenerateDay(),
            refreshed = __instance.GetMarketRefreshDay()
        }));

    private static void BeforeMarketQuantityRefresh(Node __instance, out int __state)
    {
        int id = Interlocked.Increment(ref active.operation);
        active.CaptureMarketQuantityRefresh("before", __instance, id);
        __state = id;
    }

    private static void AfterMarketQuantityRefresh(Node __instance, [HarmonyArgument(0)] int elapsedDays, [HarmonyArgument(1)] int simulatedDay, int __state) =>
        active.CaptureMarketQuantityRefresh("after", __instance, __state, elapsedDays, simulatedDay);

    /**
        <summary>Records the stock state around a native replenishment operation to explain later quantity and price changes.</summary>
    */
    private void CaptureMarketQuantityRefresh(string phase, Node node, int id, int? days = null, int? simulatedDay = null) =>
        Observe("market.quantityRefresh." + phase, () =>
        {
            string marketNode = node.GetUID();
            var products = node.products;
            var rows = new List<object>();
            for (int index = 0; products != null && index < products.Count; index++)
            {
                var product = Read("market.quantityRefresh.product", () => ProductData(products[index]),
                    $"market={marketNode} phase={phase} index={index}");
                if (product != null) rows.Add(product);
            }
            Record("marketQuantityRefresh", new
            {
                phase,
                id,
                marketNode,
                days,
                simulatedDay,
                generated = node.GetMarketGenerateDay(),
                refreshed = node.GetMarketRefreshDay(),
                productCount = products?.Count,
                rows
            });
        });

    private static void AfterQuote(MarketQtyUI __instance, [HarmonyArgument(0)] bool reset) => active.Quote("preview", __instance, "prices", reset);
    private static void AfterQuoteValues(MarketQtyUI __instance) => active.Quote("preview", __instance, "values");
    private static void AfterQuoteInput(MarketQtyUI __instance) => active.Quote("preview", __instance, "input");
    private static void BeforeQuoteClose(MarketQtyUI __instance) => active.Quote("close.before", __instance);
    private static void BeforeQuoteConfirm(MarketQtyUI __instance) => active.Quote("confirm.before", __instance);
    private static void AfterQuoteConfirm(MarketQtyUI __instance) => active.Quote("confirm.after", __instance);

    // Capture how native controls initialize the selector and reach the sale without invoking any action.
    private static void BeforeMarketSellButton(MarketUI __instance, [HarmonyArgument(0)] int rowIndex) =>
        active.Observe("market.sellButton", () => active.Record("marketSellButton",
            new { index = rowIndex, category = __instance.category.ToString(), mode = ModeData(__instance) }));

    /**
        <summary>Observes the native selector setup before the game owns and initializes the quantity dialog.</summary>
    */
    private static void BeforeNativeQuantityOpen([HarmonyArgument(0)] GoodsDrag goodsDrag, [HarmonyArgument(1)] Il2CppSystem.Action callback, [HarmonyArgument(2)] CargoAction cargoAction) =>
        active.Observe("market.selectorOpen", () =>
        {
            var row = goodsDrag?.marketRow;
            var cargo = goodsDrag?.goodsBox;
            var goods = row?.product?.goods ?? cargo?.slot?.Goods ?? cargo?.slotOld?.goods;
            active.Record("nativeQuantityOpen", new
            {
                action = cargoAction.ToString(),
                goods = goods?.GetID(),
                name = goods?.GetName(),
                quantity = goodsDrag?.qty,
                hasCargoBox = cargo != null,
                hasMarketRow = row != null,
                shift = goodsDrag?.shift,
                channel = row?.product?.category.ToString(),
                callback = active.Read("market.selectorCallback", () => callback?.Method?.Name, cargoAction.ToString()),
                callbackOwner = active.Read("market.selectorCallbackOwner", () => callback?.Method?.DeclaringType?.FullName, cargoAction.ToString())
            });
        });

    private static void BeforeNativeQuantityClose(Caravan __instance, [HarmonyArgument(0)] bool withCallback) =>
        active.Observe("market.selectorClose", () =>
        {
            var selector = __instance.marketQtyUI;
            active.Record("nativeQuantityClose", new
            {
                withCallback = withCallback,
                action = selector?.cargoAction.ToString(),
                quantity = selector?.qty,
                confirmed = selector?.confirmed
            });
        });

    private static void BeforeCaravanSell([HarmonyArgument(0)] Goods goods, [HarmonyArgument(1)] int quantity, [HarmonyArgument(2)] int price, [HarmonyArgument(3)] bool priceWithQuantity) =>
        active.RecordCaravanSale(goods, quantity, price, null, priceWithQuantity, "goods");

    private static void BeforeCaravanSlotSell([HarmonyArgument(0)] Goods goods, [HarmonyArgument(1)] int quantity, [HarmonyArgument(2)] int price, [HarmonyArgument(3)] CargoSlotWithState slot, [HarmonyArgument(4)] bool priceWithQuantity) =>
        active.RecordCaravanSale(goods, quantity, price, slot, priceWithQuantity, "slot");

    private void RecordCaravanSale(Goods goods, int quantity, int price, CargoSlotWithState slot, bool priceWithQuantity, string overload) =>
        Observe("market.caravanSell", () => Record("caravanSell",
            new { overload, goods = goods?.GetID(), quantity, price, priceWithQuantity, fromSlot = slot != null }));

    private void Quote(string phase, MarketQtyUI ui, string boundary = null, bool? reset = null) =>
        Observe("quote:" + phase, () =>
        {
            if (ui == null)
            {
                Record("quote", new { phase, available = false });
                return;
            }
            var drag = ui.goodsDrag;
            var row = drag?.marketRow;
            var goods = row?.product?.goods ?? drag?.goodsBox?.slot?.Goods ?? drag?.goodsBox?.slotOld?.goods
                ?? drag?.targetslot?.Goods ?? drag?.targetslotOld?.goods;
            var data = new
            {
                phase,
                boundary,
                reset,
                goods = goods?.GetID(),
                name = goods?.GetName(),
                channel = row?.product?.category.ToString(),
                faction = row?.product?.faction?.GetUID(),
                action = ui.cargoAction.ToString(),
                quantity = ui.qty,
                quantityType = ui.qtyType.ToString(),
                configuredMin = ui.generalMinQty,
                configuredMax = ui.generalMaxQty,
                stackSize = goods?.qtyPerSlot,
                priceRaw = ui.price,
                displayed = Read("quote.display", () => ui.priceText?.text, phase),
                confirmed = ui.confirmed,
                massSelected = MarketQtyUI.massSelected,
                row = Read("quote.row", () => RowData(row), phase)
            };
            string marketNode = CaravanNow?.curNode?.GetUID() ?? string.Empty;
            // Price, value and input callbacks settle at different times in one selector update.
            if (phase == "preview")
                RecordChanged("quote", $"{marketNode}:{boundary}", data);
            else
            {
                Record("quote", data);
                // A new selector should capture its first quote even when it opens at the same values.
                foreach (string previewBoundary in new[] { "prices", "values", "input" })
                    lastSnapshots.Remove($"{DayStamp}:quote:{marketNode}:{previewBoundary}");
            }
        });

    /**
        <summary>Captures the transaction's initial context before the native market operation.</summary>
    */
    private static void BeforeTrade(MarketUI __instance, [HarmonyArgument(0)] MarketRowData marketRow, [HarmonyArgument(1)] int tradeSign, [HarmonyArgument(2)] bool applyReputation, out int __state)
    {
        int id = __state = Interlocked.Increment(ref active.operation);
        active.Observe("trade.before", () =>
        {
            active.Record("trade", new
            {
                phase = "before",
                id,
                sign = tradeSign,
                reputation = applyReputation,
                product = active.Read("trade.product", () => ProductData(marketRow?.product), "before"),
                row = active.Read("trade.row", () => RowData(marketRow), "before"),
                mode = ModeData(__instance)
            });
            active.CaptureCaravan("trade.before", CaravanNow, id);
        });
    }

    /**
        <summary>Records the final state after the original transaction has returned.</summary>
    */
    private static void AfterTrade(MarketUI __instance, [HarmonyArgument(0)] MarketRowData marketRow, bool __result, int __state) =>
        active.Observe("trade.after", () =>
        {
            active.Record("trade", new
            {
                phase = "after",
                id = __state,
                result = __result,
                missingBefore = __state == 0,
                product = active.Read("trade.product", () => ProductData(marketRow?.product), "after"),
                row = active.Read("trade.row", () => RowData(marketRow), "after"),
                mode = ModeData(__instance)
            });
            active.CaptureCaravan("trade.after", CaravanNow, __state);
        });

    private static void BeforeBuyCallback(MarketUI __instance, out int __state) => __state = active.BeforeQuantityCallback("buy", __instance);
    private static void BeforeSellCallback(MarketUI __instance, out int __state) => __state = active.BeforeQuantityCallback("sell", __instance);

    private int BeforeQuantityCallback(string side, MarketUI market)
    {
        int id = Interlocked.Increment(ref operation);
        Observe("quantity.before", () =>
        {
            Record("quantityCallback", new { id, phase = "before", side, mode = ModeData(market) });
            CaptureCaravan("quantity.before", CaravanNow, id);
        });
        return id;
    }

    private static void AfterQuantityCallback(MarketUI __instance, int __state) =>
        active.Observe("quantity.after", () =>
        {
            active.Record("quantityCallback", new { id = __state, phase = "after", missingBefore = __state == 0, mode = ModeData(__instance) });
            active.CaptureCaravan("quantity.after", CaravanNow, __state);
        });

    private static void BeforeProductPrice([HarmonyArgument(0)] MarketProduct product, out object __state)
    {
        object values = null;
        active.Observe("price.before", () =>
        {
            values = ProductData(product);
        });
        __state = values;
    }

    private static void AfterProductPrice([HarmonyArgument(0)] MarketProduct product, [HarmonyArgument(1)] int quantityChange, [HarmonyArgument(2)] bool singleQuantity, [HarmonyArgument(3)] bool actualTrade, object __state) =>
        active.Observe("price.after", () =>
        {
            if (product == null || __state == null) return;
            active.RecordPricing("productPrice", new
            {
                qtyChange = quantityChange,
                singleQty = singleQuantity,
                actualTrade = actualTrade,
                before = __state,
                after = ProductData(product)
            });
        });

    private static void AfterNativeSellPrice([HarmonyArgument(0)] int buyPriceInput, [HarmonyArgument(1)] Node marketNode, [HarmonyArgument(2)] string goodsId, [HarmonyArgument(3)] bool noChanger, [HarmonyArgument(4)] SourceLevelCategory sourceLevel,
        [HarmonyArgument(5)] int settlementLevel, [HarmonyArgument(6)] bool simulate, int __result) =>
        active.Observe("native.sellPrice", () => active.RecordPricing("sellPrice", new
        {
            buyPriceInput = buyPriceInput,
            marketNode = marketNode?.GetUID(),
            goods = goodsId,
            noChanger = noChanger,
            source = sourceLevel.ToString(),
            settlementLevel = settlementLevel,
            simulate = simulate,
            sellPrice = __result
        }));

    private static void AfterNativeLocalPrice([HarmonyArgument(0)] Node marketNode, [HarmonyArgument(1)] string goodsId, [HarmonyArgument(2)] int requestedDay, [HarmonyArgument(3)] bool importNode,
        [HarmonyArgument(4)] Il2CppSystem.Collections.Generic.List<ConditionEntry> sourceConditions, [HarmonyArgument(5)] Il2CppSystem.Collections.Generic.List<ConditionEntry> importConditions,
        [HarmonyArgument(6)] SourceLevelCategory sourceLevel, [HarmonyArgument(7)] SettlementType settlementType, [HarmonyArgument(8)] int basePrice, [HarmonyArgument(9)] WareRarity rarity, [HarmonyArgument(10)] float importLocalPrice, [HarmonyArgument(11)] float importPrice,
        [HarmonyArgument(12)] float importDistanceFactor, [HarmonyArgument(13)] bool simulate, int __result) =>
        active.Observe("native.localPrice", () => active.RecordPricing("localPrice", new
        {
            marketNode = marketNode?.GetUID(),
            goods = goodsId,
            requestedDay = requestedDay,
            importNode = importNode,
            sourceConditions = sourceConditions?.Count,
            importConditions = importConditions?.Count,
            source = sourceLevel.ToString(),
            settlementType = settlementType.ToString(),
            basePrice = basePrice,
            rarity = rarity.ToString(),
            importLocalPrice = importLocalPrice,
            importPrice = importPrice,
            importDistanceFactor = importDistanceFactor,
            simulate = simulate,
            price = __result
        }));

    /**
        <summary>Records native quantity calculations for observed goods when market refresh diagnostics are enabled.</summary>
    */
    private static void AfterNativeMarketQuantity([HarmonyArgument(0)] Node market, [HarmonyArgument(1)] string goodsId, [HarmonyArgument(2)] int requestedDay, [HarmonyArgument(3)] bool importNode, [HarmonyArgument(6)] SourceLevelCategory sourceLevel,
        [HarmonyArgument(7)] SettlementType settlementType, [HarmonyArgument(8)] WareRarity rarity, [HarmonyArgument(10)] bool simulate, [HarmonyArgument(11)] int rangeSelector, int __result)
    {
        const string supplies = "recSD8bVqrTgbZr4p";
        if (string.IsNullOrEmpty(goodsId) || market == null) return;
        active.Observe("native.marketQuantity", () =>
        {
            string marketNode = market.GetUID();
            string kind = goodsId == supplies ? "nativeSupplyQuantity" : "nativeTradeQuantity";
            active.RecordChanged(kind, $"{marketNode}:{goodsId}:{requestedDay}:{importNode}:{simulate}:{rangeSelector}", new
            {
                marketNode,
                goods = goodsId,
                requestedDay,
                importNode,
                source = sourceLevel.ToString(),
                settlementType = settlementType.ToString(),
                rarity = rarity.ToString(),
                simulate,
                rangeSelector,
                quantity = __result
            });
        });
    }

    private static void BeforeMoney(Caravan __instance, out int? __state)
    {
        int? value = null;
        active.Observe("money.before", () => value = __instance.GetMoney());
        __state = value;
    }

    private static void AfterMoney(Caravan __instance, [HarmonyArgument(0)] int requestedChange, int? __state) =>
        active.Observe("money.after", () => active.Record("money", new
        { requested = requestedChange, before = __state, after = __instance.GetMoney() }));

    private static void BeforeSupply(Caravan __instance, out int? __state)
    {
        int? value = null;
        active.Observe("supply.before", () => value = __instance.GetProperty(Prop.Supplies, true));
        __state = value;
    }

    private static void AfterSupply(Caravan __instance, [HarmonyArgument(0)] int requestedChange, bool __result, int? __state) =>
        active.Observe("supply.after", () => active.Record("supply", new
        { requested = requestedChange, before = __state, after = __instance.GetProperty(Prop.Supplies, true), result = __result }));

    private static void BeforeReputation(Faction __instance, out int? __state)
    {
        int? value = null;
        active.Observe("reputation.before", () => value = __instance.GetReputation());
        __state = value;
    }

    private static void AfterReputation(Faction __instance, [HarmonyArgument(0)] int requestedChange, [HarmonyArgument(1)] bool direct, int? __state) =>
        active.Observe("reputation.after", () => active.Record("reputation", new
        {
            faction = __instance.GetUID(),
            requested = requestedChange,
            direct = direct,
            before = __state,
            after = __instance.GetReputation(),
            debt = __instance.GetRepuDebt()
        }));
}
