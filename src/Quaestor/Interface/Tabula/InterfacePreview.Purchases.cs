using UnityEngine;
using Vagrus;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    /**
        <summary>Displays the estimated cost, margin and lot quantity from a planned purchase.</summary>
    */
    private void RenderTradePurchase(RectTransform row, TradePlanner.TradeRow trade, TradePlanner.TradePurchase purchase)
    {
        DrawTabulaGoods(row, Goods.FindByUID(purchase.Product.Id), purchase.Product.Name, purchase.Product.Id);
        string quantity = $"Buy {MarketBrowse.StackLabel(trade.Units, trade.StackSize)}";
        string units = $" ({trade.Units} units)";
        bool local = trade.StopIndex == 0 && CurrentActionMarket() == trade.MarketId;
        if (local)
        {
            var button = LocalRowButton(row, "Buy", purchase.CanBuy ? () => BuyTradeGoods(trade) : null);
            StackCell(button, purchase.CanBuy ? Paper : Muted, null, quantity, units);
        }
        else StackCell(row, 1, Blue, null, quantity, units);
        Cell(row, 2, $"Est. cost −{FormatProjectedCash(-(long)trade.Total)}", Red, 14, topHalf: true);
        Cell(row, 2, $"Est. profit {FormatMarketMargin(purchase.Profit)}", Green, 13, bottomHalf: true);
        Cell(row, 3, FormatProjectedCash(trade.TotalCash), Ink, 15);
        Cell(row, 4, SettlementName(trade.MarketId), local ? Blue : Ink, 15, topHalf: true);
        string destination = $"Sell in {SettlementName(purchase.ResaleMarket)}";
        if (purchase.CarryDays is int days) destination += $" · Carry ~{days}d";
        Cell(row, 4, destination, Muted, 12, bottomHalf: true);
        DrawCargoChange(row, trade);
        FreeSlotsCell(row, trade.FreeMainSlots);
    }

    /**
        <summary>Opens the native buy selector for an actionable planned purchase.</summary>
    */
    private void BuyTradeGoods(TradePlanner.TradeRow trade)
    {
        if (!CanActAt(trade.MarketId) || TradeRefreshInProgress) return;
        nextTradeRefresh = 0;
        RefreshTradePlan();
        if (displayedTradeRows?.Exists(row => row.StopIndex == 0 && row.MarketId == trade.MarketId && row.GoodsId == trade.GoodsId &&
            row.Units == trade.Units && row.Purchase is { CanBuy: true }) != true) return;
        BeginDirectBuy(trade.MarketId, trade.Purchase.Value.Product, trade.Units);
    }
}
