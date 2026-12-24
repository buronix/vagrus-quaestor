using System;
using UnityEngine;
using Vagrus;
using Vagrus.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private (string Market, MarketBrowse.Product Product, int Quantity, float Expires)? pendingDirectBuy;
    private BuySelector directBuy;

    /**
        <summary>Tracks the native market selector from opening through confirmation, cancellation or expiry.</summary>
    */
    private sealed class BuySelector
    {
        internal string Market;
        internal MarketBrowse.Product Product;
        internal MarketUI Owner;
        internal GoodsDrag Drag;
        internal int InitialQuantity;
        internal float Expires;
        internal bool Opened;
        internal bool Submitted;
        internal bool Bought;
    }

    /**
        <summary>Starts the native purchase selector flow with the requested quantity and current settlement.</summary>
    */
    private void BeginDirectBuy(string marketId, MarketBrowse.Product product, int quantity)
    {
        if (!directTradeReady)
        {
            ShowBuyReview(marketId, product, quantity);
            return;
        }

        pendingDirectBuy = (marketId, product, quantity, Time.unscaledTime + 2);
        ShowTradeRefreshBlocker();
        try
        {
            PrepareDirectTrade();
        }
        catch (Exception error)
        {
            pendingDirectBuy = null;
            ReportInterfaceReadError("preparing direct buy", error);
            ShowBuyReview(marketId, product, quantity);
            return;
        }
        TryOpenDirectBuy();
    }

    /**
        <summary>Waits for the native cargo market to become available before handing it the requested goods and quantity.</summary>
    */
    private void TryOpenDirectBuy()
    {
        if (pendingDirectBuy is not { } pending) return;
        if (!CanActAt(pending.Market))
        {
            pendingDirectBuy = null;
            return;
        }

        try
        {
            var market = ReadyDirectTradeMarket();
            var row = FindBuyRow(market, pending.Product.Id);
            if (row != null)
            {
                int stock = row.product.qty;
                int quantity = pending.Quantity;
                if (quantity > stock)
                {
                    pendingDirectBuy = null;
                    nextTradeRefresh = 0;
                    return;
                }
                var drag = GoodsDrag.CreateFake(row);
                if (drag == null || drag.marketRow?.Pointer != row.Pointer)
                    throw new InvalidOperationException("The native purchase context is unavailable.");

                drag.qty = quantity;
                drag.shift = true;
                var buy = new BuySelector
                {
                    Market = pending.Market,
                    Product = pending.Product,
                    Owner = market,
                    Drag = drag,
                    InitialQuantity = quantity,
                    Expires = Time.unscaledTime + 1
                };
                pendingDirectBuy = null;
                directBuy = buy;
                // A native DragBuy uses the market row. Its close callback also runs on Cancel.
                caravan.OpenMarketQtyUI(drag, (Il2CppSystem.Action)(() => ConfirmDirectBuy(buy)), CargoAction.DragBuy);
                log.LogInfo($"QUAESTOR_LOCAL_BUY opened goods={buy.Product.Id} requested={quantity} stock={stock}");
                return;
            }
            if (Time.unscaledTime < pending.Expires) return;
        }
        catch (Exception error)
        {
            directBuy = null;
            ReportInterfaceReadError("opening direct buy", error);
        }
        pendingDirectBuy = null;
        if (!caravan.IsOpenMarketQtyUI()) ShowBuyReview(pending.Market, pending.Product, pending.Quantity);
    }

    private static MarketRowData FindBuyRow(MarketUI market, string goodsId)
    {
        if (market == null || market.category != MarketCategory.Cargo) return null;
        var rows = market.MarketRows;
        for (int i = 0; rows != null && i < rows.Count; i++)
        {
            var row = rows[i]?.TryCast<MarketRowData>();
            var product = row?.product;
            if (row?.buyEnabled == true && product != null && product.category == MarketCategory.Cargo &&
                product.qty >= 1 && product.goods?.GetID() == goodsId && MarketUI.IsBuyEnabled(product))
                return row;
        }
        return null;
    }

    private static bool OwnsBuySelector(MarketQtyUI selector, BuySelector buy) =>
        selector != null && selector.cargoAction == CargoAction.DragBuy &&
        selector.goodsDrag?.Pointer == buy.Drag.Pointer;

    /**
        <summary>Verifies the selector, market and available stock still match the action at confirmation.</summary>
    */
    private bool CanConfirmDirectBuy(MarketQtyUI selector, BuySelector buy)
    {
        if (directBuy != buy || buy.Submitted || CurrentActionMarket() != buy.Market ||
            !BaseUIEx.IsOpenMarketUI || BaseUIEx.MarketUI?.Pointer != buy.Owner.Pointer || selector.qty <= 0)
            return false;
        var row = FindBuyRow(buy.Owner, buy.Product.Id);
        return row != null && row.Pointer == buy.Drag.marketRow?.Pointer && selector.qty <= row.product.qty;
    }

    private void ConfirmDirectBuy(BuySelector buy)
    {
        try
        {
            var selector = caravan.marketQtyUI;
            if (!OwnsBuySelector(selector, buy) || !selector.confirmed || !CanConfirmDirectBuy(selector, buy)) return;
            buy.Submitted = true;
            buy.Expires = Time.unscaledTime + .5f;
            int before = caravan.GetMoney();
            int quantity = selector.qty;
            buy.Owner.QtyBuyCallBack();
            int change = caravan.GetMoney() - before;
            buy.Bought = change < 0;
            if (buy.Bought) RecordPlannedTrade(buy.Market, buy.Product.Id, quantity, change, Math.Max(0, buy.InitialQuantity - quantity));
            log.LogInfo($"QUAESTOR_LOCAL_BUY confirmed goods={buy.Product.Id} units={quantity} debit={-change}");
        }
        catch (Exception error) { ReportInterfaceReadError("confirming direct buy", error); }
    }

    private void UpdateDirectBuy()
    {
        var buy = directBuy;
        if (buy == null) return;
        try
        {
            if (caravan.IsOpenMarketQtyUI())
            {
                var selector = caravan.marketQtyUI;
                if (buy.Opened || !OwnsBuySelector(selector, buy)) return;
                buy.Opened = true;
                SetTradeQuantity(selector, buy.InitialQuantity);
                return;
            }

            var cargo = caravan.cargo;
            if (Time.unscaledTime < buy.Expires && (!buy.Opened ||
                (buy.Submitted && cargo != null && (cargo._viewModelDirty || cargo._viewModelNeedsRebuild)))) return;
            if (tradeTab == TradeTab.Tabula) resetTradeScroll |= buy.Bought;
            directBuy = null;
            nextTradeRefresh = 0;
            if (!buy.Opened && CanActAt(buy.Market))
                ShowBuyReview(buy.Market, buy.Product, buy.InitialQuantity);
        }
        catch (Exception error)
        {
            directBuy = null;
            nextTradeRefresh = 0;
            ReportInterfaceReadError("refreshing after direct buy", error);
        }
    }
}
