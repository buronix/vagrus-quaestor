using System;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using Vagrus;
using Vagrus.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private bool directTradeReady;
    private (TradePlanner.TradeRow Row, string Name, float Expires)? pendingDirectSale;
    private SaleSelector directSale;

    /**
        <summary>Tracks the native cargo sale selector and the projected Tabula row until the action resolves.</summary>
    */
    private sealed class SaleSelector
    {
        internal MarketUI Market;
        internal CargoUI Cargo;
        internal CargoAction Action;
        internal GoodsDrag Drag;
        internal TradePlanner.TradeRow Row;
        internal string Name;
        internal float Expires;
        internal bool Opened;
        internal bool Submitted;
        internal bool Sold;
    }

    private void InstallDirectTrade(Harmony harmony)
    {
        try
        {
            var check = AccessTools.DeclaredMethod(typeof(MarketQtyUI), "ButtonCheck", Type.EmptyTypes)
                ?? throw new MissingMethodException(nameof(MarketQtyUI), "ButtonCheck");
            harmony.Patch(check, prefix: new HarmonyMethod(typeof(InterfacePreview), nameof(BeforeDirectTradeConfirm)));
            directTradeReady = true;
        }
        catch (Exception error) { ReportInterfaceReadError("installing direct trade", error); }
    }

    /**
        <summary>Starts the native sale selector flow from the corresponding planned cargo row.</summary>
    */
    private void BeginDirectSale(TradePlanner.TradeRow sale, string name)
    {
        if (!directTradeReady || sale.Units <= 0 || !caravan.curNode.IsMarketEnabled())
        {
            ReportSaleUnavailable(sale, name, "ordinary market or quantity selector unavailable");
            return;
        }
        nextTradeRefresh = 0;
        RefreshTradePlan();
        if (displayedTradeRows?.Exists(row => row.Accept == null && row.TurnIn == null && row.Buy == null && row.Purchase == null &&
            row.StopIndex == 0 && row.MarketId == sale.MarketId && row.GoodsId == sale.GoodsId &&
            row.Units == sale.Units && CanSellCircuitRow(row)) != true) return;

        pendingDirectSale = (sale, name, Time.unscaledTime + 2);
        ShowTradeRefreshBlocker();
        try
        {
            PrepareDirectTrade();
        }
        catch (Exception error)
        {
            ClearDirectSale();
            ReportInterfaceReadError("preparing direct sale", error);
            ReportSaleUnavailable(sale, name, "market preparation failed");
            return;
        }
        TryOpenDirectSale();
    }

    private void TryOpenDirectSale()
    {
        if (pendingDirectSale is not { } pending) return;
        if (!CanActAt(pending.Row.MarketId))
        {
            pendingDirectSale = null;
            return;
        }
        try
        {
            var market = ReadyDirectTradeMarket();
            if (market != null)
            {
                var row = FindSellRow(market, pending.Row.GoodsId);
                var drag = row == null ? null : GoodsDrag.CreateFake(row);
                if (drag?.goodsBox != null && drag.marketRow?.Pointer == row.Pointer)
                {
                    // The native market's quantity sale carries both the market row and a synthetic cargo box.
                    drag.shift = false;
                    OpenDirectSale(pending.Row, pending.Name, market, drag, CargoAction.MassSell);
                    return;
                }
                if (TryFindSaleBox(pending.Row.GoodsId, out var cargo, out var box))
                {
                    OpenDirectSale(pending.Row, pending.Name, market, new GoodsDrag { goodsBox = box, shift = true },
                        CargoAction.DragSell, cargo);
                    return;
                }
            }
            if (Time.unscaledTime < pending.Expires) return;
            pendingDirectSale = null;
            ReportSaleUnavailable(pending.Row, pending.Name, "no enabled market row or matching cargo box");
        }
        catch (Exception error)
        {
            ClearDirectSale();
            ReportInterfaceReadError("opening direct sale", error);
            if (CanActAt(pending.Row.MarketId)) ReportSaleUnavailable(pending.Row, pending.Name, "selector open failed");
        }
    }

    private void OpenDirectSale(TradePlanner.TradeRow sale, string name, MarketUI market, GoodsDrag drag,
        CargoAction action, CargoUI cargo = null)
    {
        drag.qty = sale.Units;
        var selector = new SaleSelector
        {
            Market = market,
            Cargo = cargo,
            Action = action,
            Drag = drag,
            Row = sale,
            Name = name,
            Expires = Time.unscaledTime + 1
        };
        pendingDirectSale = null;
        directSale = selector;
        if (cargo != null) cargo.goodsDrag = drag;
        caravan.OpenMarketQtyUI(drag, (Il2CppSystem.Action)(() => ConfirmDirectSale(selector)), action);
        log.LogInfo($"QUAESTOR_LOCAL_SALE opened goods={sale.GoodsId} requested={sale.Units} action={action}");
    }

    private static MarketRowData FindSellRow(MarketUI market, string goodsId)
    {
        var rows = market.MarketRows;
        for (int i = 0; rows != null && i < rows.Count; i++)
        {
            var row = rows[i]?.TryCast<MarketRowData>();
            if (row?.sellEnabled == true && row.product?.category == MarketCategory.Cargo &&
                row.product.goods?.GetID() == goodsId) return row;
        }
        return null;
    }

    /**
        <summary>Resolves the current cargo slot for the requested goods instead of retaining a stale native row reference.</summary>
    */
    private bool TryFindSaleBox(string goodsId, out CargoUI owner, out GoodsBox box)
    {
        owner = caravan.cargoUI;
        box = null;
        if (owner == null || owner.goodsDrag != null || owner.goodsBoxDrag != null ||
            !BaseUIEx.IsOpenCargoUI || !OrdinaryMarketBuys(goodsId)) return false;
        var boxes = owner.goodsBoxes;
        for (int i = 0; boxes != null && i < boxes.Count; i++)
        {
            var candidate = boxes[i];
            var slot = candidate?.slot;
            const CargoSlotType available = CargoSlotType.Main | CargoSlotType.Available;
            if (slot == null || (slot.Type & available) != available || slot.IsStashSlot() || slot.Quantity <= 0 ||
                slot.Goods?.GetID() != goodsId) continue;
            box = candidate;
            return true;
        }
        return false;
    }

    private bool OrdinaryMarketBuys(string goodsId)
    {
        var products = caravan.curNode?.products;
        for (int i = 0; products != null && i < products.Count; i++)
        {
            var product = products[i];
            if (product != null && product.category == MarketCategory.Cargo && product.goods?.GetID() == goodsId &&
                MarketUI.IsSellEnabled(product)) return true;
        }
        return false;
    }

    private static bool BeforeDirectTradeConfirm(MarketQtyUI __instance)
    {
        var preview = active;
        var buy = preview?.directBuy;
        if (buy != null && OwnsBuySelector(__instance, buy))
        {
            try { return preview.CanConfirmDirectBuy(__instance, buy); }
            catch (Exception error) { preview.ReportInterfaceReadError("validating direct buy", error); }
            return false;
        }
        var sale = preview?.directSale;
        if (sale == null || !OwnsSaleSelector(__instance, sale)) return true;
        try
        {
            if (!preview.CanConfirmDirectSale(sale)) return false;
            if (__instance.qty <= sale.Row.Units) return __instance.qty > 0;
            SetTradeQuantity(__instance, sale.Row.Units);
        }
        catch (Exception error) { preview.ReportInterfaceReadError("validating direct sale", error); }
        return false;
    }

    private static bool OwnsSaleSelector(MarketQtyUI selector, SaleSelector sale) =>
        selector != null && selector.cargoAction == sale.Action &&
        selector.goodsDrag?.Pointer == sale.Drag.Pointer;

    /**
        <summary>Checks that the sale selector still belongs to the current native market and requested cargo.</summary>
    */
    private bool CanConfirmDirectSale(SaleSelector sale)
    {
        if (directSale != sale || sale.Submitted || CurrentActionMarket() != sale.Row.MarketId ||
            !BaseUIEx.IsOpenMarketUI || BaseUIEx.MarketUI?.Pointer != sale.Market.Pointer ||
            sale.Market.category != MarketCategory.Cargo) return false;
        if (sale.Action == CargoAction.MassSell)
        {
            var row = FindSellRow(sale.Market, sale.Row.GoodsId);
            return row != null && row.Pointer == sale.Drag.marketRow?.Pointer;
        }
        return sale.Cargo != null && sale.Cargo.goodsDrag?.Pointer == sale.Drag.Pointer &&
            sale.Drag.goodsBox?.slot?.Goods?.GetID() == sale.Row.GoodsId && OrdinaryMarketBuys(sale.Row.GoodsId);
    }

    private void ConfirmDirectSale(SaleSelector sale)
    {
        try
        {
            var selector = caravan.marketQtyUI;
            if (!OwnsSaleSelector(selector, sale) || !selector.confirmed || selector.qty <= 0 ||
                selector.qty > sale.Row.Units || !CanConfirmDirectSale(sale)) return;
            sale.Submitted = true;
            int before = caravan.GetMoney();
            int quantity = selector.qty;
            if (sale.Action == CargoAction.MassSell) sale.Market.QtySellCallBack();
            else sale.Cargo.QtySellCallBack();
            int change = caravan.GetMoney() - before;
            sale.Sold = change > 0;
            if (sale.Sold) RecordPlannedTrade(sale.Row.MarketId, sale.Row.GoodsId, -quantity, change);
            sale.Expires = Time.unscaledTime + .5f;
            log.LogInfo($"QUAESTOR_LOCAL_SALE confirmed goods={sale.Row.GoodsId} amount={caravan.GetMoney() - before}");
        }
        catch (Exception error) { ReportInterfaceReadError("confirming direct sale", error); }
    }

    private static void SetTradeQuantity(MarketQtyUI selector, int quantity)
    {
        selector.InputOnValueChange(quantity.ToString(CultureInfo.InvariantCulture));
        selector.UpdateInputTextFromQty();
    }

    private void UpdateDirectSale()
    {
        var sale = directSale;
        if (sale == null) return;
        try
        {
            if (caravan.IsOpenMarketQtyUI())
            {
                var selector = caravan.marketQtyUI;
                if (sale.Opened || !OwnsSaleSelector(selector, sale)) return;
                sale.Opened = true;
                SetTradeQuantity(selector, sale.Row.Units);
                return;
            }

            var cargo = caravan.cargo;
            if (Time.unscaledTime < sale.Expires && (!sale.Opened ||
                (sale.Sold && cargo != null && (cargo._viewModelDirty || cargo._viewModelNeedsRebuild)))) return;
            resetTradeScroll |= sale.Sold;
            nextTradeRefresh = 0;
            ClearDirectSale();
            if (!sale.Opened && CanActAt(sale.Row.MarketId))
            {
                ReportSaleUnavailable(sale.Row, sale.Name, $"selector did not open for {sale.Action}");
            }
        }
        catch (Exception error)
        {
            ClearDirectSale();
            ReportInterfaceReadError("refreshing after direct sale", error);
        }
    }

    private void ClearDirectSale()
    {
        pendingDirectSale = null;
        var sale = directSale;
        directSale = null;
        if (sale?.Cargo != null && sale.Cargo.goodsDrag?.Pointer == sale.Drag.Pointer)
            sale.Cargo.goodsDrag = null;
    }

    private void ReportSaleUnavailable(TradePlanner.TradeRow sale, string goodsName, string reason)
    {
        log.LogWarning($"QUAESTOR_LOCAL_SALE unavailable goods={sale.GoodsId} market={sale.MarketId}: {reason}");
        if (!caravan.IsOpenMarketQtyUI())
            caravan.OpenMessageBoxUI($"The local sale selector is unavailable for {goodsName}.");
    }
}
