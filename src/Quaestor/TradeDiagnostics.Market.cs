using System;
using System.Collections.Generic;
using System.Threading;
using Vagrus;
using Vagrus.UI;

namespace VagrusQuaestor;

public sealed partial class TradeDiagnostics
{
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

    private static void AfterMarketGeneration(Node __instance, int __0) =>
        active.Observe("market.generate", () => active.Record("marketGeneration", new
        {
            marketNode = __instance.GetUID(),
            requestedDay = __0,
            generated = __instance.GetMarketGenerateDay(),
            refreshed = __instance.GetMarketRefreshDay()
        }));

    private static void BeforeMarketQuantityRefresh(Node __instance, out int __state)
    {
        int id = Interlocked.Increment(ref active.operation);
        active.CaptureMarketQuantityRefresh("before", __instance, id);
        __state = id;
    }

    private static void AfterMarketQuantityRefresh(Node __instance, int __0, int __1, int __state) =>
        active.CaptureMarketQuantityRefresh("after", __instance, __state, __0, __1);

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

    private static void AfterQuote(MarketQtyUI __instance, bool __0) => active.Quote("preview", __instance, "prices", __0);
    private static void AfterQuoteValues(MarketQtyUI __instance) => active.Quote("preview", __instance, "values");
    private static void AfterQuoteInput(MarketQtyUI __instance) => active.Quote("preview", __instance, "input");
    private static void BeforeQuoteClose(MarketQtyUI __instance) => active.Quote("close.before", __instance);
    private static void BeforeQuoteConfirm(MarketQtyUI __instance) => active.Quote("confirm.before", __instance);
    private static void AfterQuoteConfirm(MarketQtyUI __instance) => active.Quote("confirm.after", __instance);

    // Capture how native controls initialize the selector and reach the sale without invoking any action.
    private static void BeforeMarketSellButton(MarketUI __instance, int __0) =>
        active.Observe("market.sellButton", () => active.Record("marketSellButton",
            new { index = __0, category = __instance.category.ToString(), mode = ModeData(__instance) }));

    private static void BeforeNativeQuantityOpen(GoodsDrag __0, Il2CppSystem.Action __1, CargoAction __2) =>
        active.Observe("market.selectorOpen", () =>
        {
            var row = __0?.marketRow;
            var cargo = __0?.goodsBox;
            var goods = row?.product?.goods ?? cargo?.slot?.Goods ?? cargo?.slotOld?.goods;
            active.Record("nativeQuantityOpen", new
            {
                action = __2.ToString(),
                goods = goods?.GetID(),
                name = goods?.GetName(),
                quantity = __0?.qty,
                hasCargoBox = cargo != null,
                hasMarketRow = row != null,
                shift = __0?.shift,
                channel = row?.product?.category.ToString(),
                callback = active.Read("market.selectorCallback", () => __1?.Method?.Name, __2.ToString()),
                callbackOwner = active.Read("market.selectorCallbackOwner", () => __1?.Method?.DeclaringType?.FullName, __2.ToString())
            });
        });

    private static void BeforeNativeQuantityClose(Caravan __instance, bool __0) =>
        active.Observe("market.selectorClose", () =>
        {
            var selector = __instance.marketQtyUI;
            active.Record("nativeQuantityClose", new
            {
                withCallback = __0,
                action = selector?.cargoAction.ToString(),
                quantity = selector?.qty,
                confirmed = selector?.confirmed
            });
        });

    private static void BeforeCaravanSell(Goods __0, int __1, int __2, bool __3) =>
        active.RecordCaravanSale(__0, __1, __2, null, __3, "goods");

    private static void BeforeCaravanSlotSell(Goods __0, int __1, int __2, CargoSlotWithState __3, bool __4) =>
        active.RecordCaravanSale(__0, __1, __2, __3, __4, "slot");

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

    private static void BeforeTrade(MarketUI __instance, MarketRowData __0, int __1, bool __2, out int __state)
    {
        int id = __state = Interlocked.Increment(ref active.operation);
        active.Observe("trade.before", () =>
        {
            active.Record("trade", new
            {
                phase = "before",
                id,
                sign = __1,
                reputation = __2,
                product = active.Read("trade.product", () => ProductData(__0?.product), "before"),
                row = active.Read("trade.row", () => RowData(__0), "before"),
                mode = ModeData(__instance)
            });
            active.CaptureCaravan("trade.before", CaravanNow, id);
        });
    }

    private static void AfterTrade(MarketUI __instance, MarketRowData __0, bool __result, int __state) =>
        active.Observe("trade.after", () =>
        {
            active.Record("trade", new
            {
                phase = "after",
                id = __state,
                result = __result,
                missingBefore = __state == 0,
                product = active.Read("trade.product", () => ProductData(__0?.product), "after"),
                row = active.Read("trade.row", () => RowData(__0), "after"),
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

    private static void BeforeProductPrice(MarketProduct __0, out object __state)
    {
        object values = null;
        active.Observe("price.before", () =>
        {
            values = ProductData(__0);
        });
        __state = values;
    }

    private static void AfterProductPrice(MarketProduct __0, int __1, bool __2, bool __3, object __state) =>
        active.Observe("price.after", () =>
        {
            if (__0 == null || __state == null) return;
            active.RecordPricing("productPrice", new
            {
                qtyChange = __1,
                singleQty = __2,
                actualTrade = __3,
                before = __state,
                after = ProductData(__0)
            });
        });

    private static void AfterNativeSellPrice(int __0, Node __1, string __2, bool __3, SourceLevelCategory __4,
        int __5, bool __6, int __result) =>
        active.Observe("native.sellPrice", () => active.RecordPricing("sellPrice", new
        {
            buyPriceInput = __0,
            marketNode = __1?.GetUID(),
            goods = __2,
            noChanger = __3,
            source = __4.ToString(),
            settlementLevel = __5,
            simulate = __6,
            sellPrice = __result
        }));

    private static void AfterNativeLocalPrice(Node __0, string __1, int __2, bool __3,
        Il2CppSystem.Collections.Generic.List<ConditionEntry> __4, Il2CppSystem.Collections.Generic.List<ConditionEntry> __5,
        SourceLevelCategory __6, SettlementType __7, int __8, WareRarity __9, float __10, float __11,
        float __12, bool __13, int __result) =>
        active.Observe("native.localPrice", () => active.RecordPricing("localPrice", new
        {
            marketNode = __0?.GetUID(),
            goods = __1,
            requestedDay = __2,
            importNode = __3,
            sourceConditions = __4?.Count,
            importConditions = __5?.Count,
            source = __6.ToString(),
            settlementType = __7.ToString(),
            basePrice = __8,
            rarity = __9.ToString(),
            importLocalPrice = __10,
            importPrice = __11,
            importDistanceFactor = __12,
            simulate = __13,
            price = __result
        }));

    private static void AfterNativeMarketQuantity(Node __0, string __1, int __2, bool __3, SourceLevelCategory __6,
        SettlementType __7, WareRarity __8, bool __10, int __11, int __result)
    {
        const string supplies = "recSD8bVqrTgbZr4p";
        const string ceruleus = "recPm13yMwvQU9ny8";
        const string lumen = "nodCERF3LdUZu69c602w";
        if (__1 is not (supplies or ceruleus) || __0 == null) return;
        // Compare Lumen's recorded crystal stock with the game's own calculation when it occurs.
        active.Observe("native.marketQuantity", () =>
        {
            string marketNode = __0.GetUID();
            if (__1 == ceruleus && marketNode != lumen) return;
            string kind = __1 == supplies ? "nativeSupplyQuantity" : "nativeTradeQuantity";
            active.RecordChanged(kind, $"{marketNode}:{__1}:{__2}:{__3}:{__10}:{__11}", new
            {
                marketNode,
                goods = __1,
                requestedDay = __2,
                importNode = __3,
                source = __6.ToString(),
                settlementType = __7.ToString(),
                rarity = __8.ToString(),
                simulate = __10,
                rangeSelector = __11,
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

    private static void AfterMoney(Caravan __instance, int __0, int? __state) =>
        active.Observe("money.after", () => active.Record("money", new
        { requested = __0, before = __state, after = __instance.GetMoney() }));

    private static void BeforeSupply(Caravan __instance, out int? __state)
    {
        int? value = null;
        active.Observe("supply.before", () => value = __instance.GetProperty(Prop.Supplies, true));
        __state = value;
    }

    private static void AfterSupply(Caravan __instance, int __0, bool __result, int? __state) =>
        active.Observe("supply.after", () => active.Record("supply", new
        { requested = __0, before = __state, after = __instance.GetProperty(Prop.Supplies, true), result = __result }));

    private static void BeforeReputation(Faction __instance, out int? __state)
    {
        int? value = null;
        active.Observe("reputation.before", () => value = __instance.GetReputation());
        __state = value;
    }

    private static void AfterReputation(Faction __instance, int __0, bool __1, int? __state) =>
        active.Observe("reputation.after", () => active.Record("reputation", new
        {
            faction = __instance.GetUID(),
            requested = __0,
            direct = __1,
            before = __state,
            after = __instance.GetReputation(),
            debt = __instance.GetRepuDebt()
        }));
}
