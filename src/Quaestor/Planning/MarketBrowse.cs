using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VagrusQuaestor;

/**
    <summary>Compares local goods with recorded resale prices using managed market observations.</summary>
*/
internal static class MarketBrowse
{
    internal enum Sort { Margin, Price, Distance }
    internal readonly record struct Travel(string Market, int Stops, long? Movement, int? Days);
    internal readonly record struct Product(string Id, string Name, int Stock, int StackSize, int BuyPrice,
        int BuyQuantity, bool Supplies, int Age = 0, int ReplenishmentFloor = 0, int[] LotPrices = null)
    {
        internal int UnitsForOneSlot => Math.Min(Stock, StackSize);
        internal int ComparisonQuantity => (int)Math.Min(Stock, 2L * StackSize);
        internal int SecondBuyQuantity => ComparisonQuantity > UnitsForOneSlot ? ComparisonQuantity : 0;
        internal bool CanBuy(int quantity) => quantity > 0 && quantity <= BuyQuantity;

        internal int UnitBuyPrice(int units) => LotPrices != null && units > 0 && units < LotPrices.Length
            ? LotPrices[units] : BuyPrice;

        internal long PurchaseCost(int units) => (long)units * UnitBuyPrice(units);

        internal int AffordableQuantity(int maximum, long cash)
        {
            if (maximum <= 0 || cash <= 0 || BuyPrice <= 0) return 0;
            if (LotPrices == null) return (int)Math.Min(maximum, cash / BuyPrice);
            while (maximum > 0 && PurchaseCost(maximum) > cash) maximum--;
            return maximum;
        }
    }

    internal readonly record struct Resale(Travel Travel, int? UnitPrice, int? Age, long? MarginPerSlot);
    internal readonly record struct Deal(Product Product, Resale? Best);

    public static IEnumerable<string> Destinations(IEnumerable<Travel> travel, string localMarket) =>
        travel.Where(stop => stop.Market != localMarket).Select(stop => stop.Market).Distinct();

    public static IReadOnlyList<Travel> FilterTravel(IReadOnlyList<Travel> travel, string destination) =>
        destination == null ? travel : travel.Where(stop => stop.Market == destination).ToList();

    public static bool HasResalePrice(Product product, IReadOnlyDictionary<string, TradePlanner.Price> prices) =>
        prices != null && prices.TryGetValue(product.Id, out var quote) && quote.PerUnit > 0;

    public static string StackLabel(int units, int stack)
    {
        decimal count = (decimal)units / stack;
        string format = units % stack != 0 && decimal.Round(count, 2) % 1 == 0 ? "0.##########" : "0.##";
        return count.ToString(format, CultureInfo.InvariantCulture);
    }

    /**
        <summary>Limits a suggested purchase by stock, price, purse and available cargo space.</summary>
    */
    public static int SuggestedLot(int stock, int stack, int price, long purse, int? slots, int partialRoom)
    {
        if (stock <= 0 || stack <= 0 || price <= 0 || purse <= 0 || !slots.HasValue) return 0;
        long capacity = (long)Math.Max(0, slots.Value) * stack + Math.Max(0, partialRoom);
        return (int)Math.Min(Math.Min(stock, 2L * stack), Math.Min(capacity, purse / price));
    }

    /**
        <summary>Calculates the estimated resale margin for the available quantity up to one cargo stack.</summary>
    */
    public static IEnumerable<Resale> Compare(Product product, IReadOnlyList<Travel> travel,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, TradePlanner.Price>> prices, string localMarket)
    {
        foreach (var destination in travel)
        {
            if (destination.Market == localMarket) continue;
            if (prices.TryGetValue(destination.Market, out var market) && market.TryGetValue(product.Id, out var quote) &&
                quote.PerUnit > 0)
            {
                int units = product.UnitsForOneSlot;
                long? margin = product.BuyPrice > 0 && units > 0
                    ? (long)quote.PerUnit * units - product.PurchaseCost(units) : null;
                yield return new Resale(destination, quote.PerUnit, quote.Age, margin);
            }
            else yield return new Resale(destination, null, null, null);
        }
    }

    /**
        <summary>Applies the selected stable resale table sort without changing the available goods.</summary>
    */
    public static IEnumerable<Resale> Order(IEnumerable<Resale> rows, Sort sort, bool ascending)
    {
        long? Value(Resale row) => sort switch
        {
            Sort.Price => row.UnitPrice,
            Sort.Distance => row.Travel.Movement,
            _ => row.MarginPerSlot
        };
        var knownFirst = rows.OrderBy(row => !Value(row).HasValue);
        var ordered = ascending ? knownFirst.ThenBy(Value) : knownFirst.ThenByDescending(Value);
        return ordered.ThenBy(row => row.Travel.Stops);
    }

    public static Resale? Best(Product product, IEnumerable<Resale> rows) =>
        product.Supplies ? null : Order(rows.Where(row => row.MarginPerSlot.HasValue),
            Sort.Margin, false).Select(row => (Resale?)row).FirstOrDefault();

    public static IEnumerable<Deal> RankDeals(IEnumerable<Deal> deals) =>
        deals.OrderByDescending(deal => deal.Best?.MarginPerSlot)
            .ThenBy(deal => deal.Product.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(deal => deal.Product.Id, StringComparer.Ordinal);
}
