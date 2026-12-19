using System;
using System.Collections.Generic;
using UnityEngine;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private readonly record struct LotPriceInput(int Stock, int Stack, int Normalized, int BuyPrice,
        SourceLevelCategory Source, bool IntegerRange, int Min, int Max, float FloatMin, float FloatMax);

    private readonly Dictionary<string, (LotPriceInput Input, int[] Prices)> lotPrices = new();
    private (string Market, int Day) lotPriceMarket;

    /**
        <summary>Invalidates cached local lot prices when the observed market or day changes.</summary>
    */
    private void PrepareLotPrices(string market, int day)
    {
        if (lotPriceMarket == (market, day)) return;
        lotPriceMarket = (market, day);
        lotPrices.Clear();
    }

    /**
        <summary>Reads native purchase prices for the available quantities so the planner can compare nonlinear lot costs.</summary>
    */
    private int[] ReadLotPrices(Node node, MarketProduct product, Goods goods, MarketBrowse.Product row)
    {
        var range = product.defMarketRange;
        if (range == null || product.normalizedPrice < 6 || row.BuyPrice <= 0 ||
            row.ComparisonQuantity <= 0 || (Game.IsPotw() && node.IsScrapheap())) return null;
        try
        {
            var source = goods.GetSourceLevelCategory(node);
            var input = new LotPriceInput(row.Stock, row.StackSize, product.normalizedPrice, row.BuyPrice,
                source, range.isInt, range.iMin, range.iMax, range.fMin, range.fMax);
            if (lotPrices.TryGetValue(row.Id, out var saved) && saved.Input == input) return saved.Prices;

            var prices = new int[row.ComparisonQuantity + 1];
            float sum = 0;
            // The ordinary native buy preview rounds the average of the prices along the stock drawdown.
            for (int units = 1; units < prices.Length; units++)
            {
                int price = input.Normalized;
                node.GetDynamicPrice(row.Id, ref price, row.Stock - units + 1, range, source);
                sum += price;
                prices[units] = Mathf.RoundToInt(sum / units);
            }
            // An unsupported market or price mode keeps the observed row price.
            if (prices[1] != row.BuyPrice || prices[^1] <= 0) prices = null;
            lotPrices[row.Id] = (input, prices);
            return prices;
        }
        catch (Exception error)
        {
            ReportInterfaceReadError("pricing local cargo lots", error);
            return null;
        }
    }
}
