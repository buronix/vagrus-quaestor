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
    private RectTransform marketPage, marketProducts, marketDetails;
    private TMP_Text marketSummary, marketSlotStatus;
    private ScrollRect marketProductScroll, marketDetailScroll;
    private string browsedMarket, selectedMarketGoods;
    private List<MarketBrowse.Deal> displayedDeals;
    private List<MarketBrowse.Resale> displayedResales;
    private string displayedMarketGoods;
    private MarketBrowse.Sort marketSort;
    private bool marketSortAscending;
    private bool marketDetailNeedsLayout;

    private void BuildMarketPage(RectTransform window)
    {
        marketPage = Rect("Market", window);
        Place(marketPage, 0, 0, 1, 1, 16, 16, -16, -91);
        var sidebar = Rect("Products", marketPage);
        Place(sidebar, 0, 0, .22f, 1, 0, 0, -6);
        var summary = Button(sidebar, "Best Deals", () => SelectMarketGoods(null));
        Place(summary, 0, 1, 1, 1, 0, -36, -13, -2);
        FillLabel(summary, "Best Deals");
        BuildMarketDestinationFilter(sidebar);
        marketProducts = Scroll(sidebar, 74, 0, 0, out marketProductScroll);

        var content = Rect("Market details", marketPage);
        Place(content, .22f, 0, 1, 1, 8);
        marketSummary = Label(content, "", 16, Blue);
        Place(marketSummary.rectTransform, 0, 1, .58f, 1, 8, -38, -4, 0);
        marketSlotStatus = Label(content, "", 15, Ink);
        Place(marketSlotStatus.rectTransform, .58f, 1, 1, 1, 4, -38, -14, 0);
        marketDetails = Scroll(content, 43, 0, 0, out marketDetailScroll);
        SetVisible(marketPage, false);
    }

    private void ClearMarketBrowse()
    {
        browsedMarket = null;
        marketDestination = null;
        marketDestinations = Array.Empty<string>();
        CloseMarketDestinationPicker();
        selectedMarketGoods = null;
        displayedMarketGoods = null;
        displayedDeals = null;
        displayedResales = null;
        marketSort = MarketBrowse.Sort.Margin;
        marketSortAscending = false;
        marketDetailNeedsLayout = true;
    }

    private void PrepareLocalMarket()
    {
        try
        {
            var cargo = caravan.cargo;
            // Opening Market is a player action. Prepare only the current native market if its snapshots are missing.
            if (!BaseUIEx.IsOpenMarketUI && ((caravan.curNode.products?.Count ?? 0) == 0 ||
                cargo == null || cargo._viewModelDirty || cargo._viewModelNeedsRebuild))
                caravan.OpenCaravanUI(true, MenuType.Market);
        }
        catch (Exception error) { ReportInterfaceReadError("preparing local market", error); }
    }

    private void SelectMarketGoods(string goodsId)
    {
        if (selectedMarketGoods == goodsId) return;
        selectedMarketGoods = goodsId;
        marketSort = MarketBrowse.Sort.Margin;
        marketSortAscending = false;
        marketDetailNeedsLayout = true;
        nextTradeRefresh = 0;
    }

    private void SortMarketDetails(MarketBrowse.Sort sort)
    {
        marketSortAscending = marketSort == sort ? !marketSortAscending : sort == MarketBrowse.Sort.Distance;
        marketSort = sort;
        marketDetailNeedsLayout = true;
        nextTradeRefresh = 0;
    }

    /**
        <summary>Refreshes local product and destination comparisons against the observed market and active itinerary.</summary>
    */
    private void RefreshMarketBrowse(List<TradePlanner.Stop> stops, IReadOnlyList<MarketBrowse.Travel> travel,
        List<MarketBrowse.Product> products, CargoSpace space)
    {
        string local = CurrentActionMarket();
        if (tradeTab != TradeTab.Market || local == null || products == null) return;
        if (browsedMarket != local)
        {
            ClearMarketBrowse();
            browsedMarket = local;
        }
        try
        {
            marketSlotStatus.text = FormatCargoSpace(space);
            RefreshMarketDestinations(travel, local);
            var filteredTravel = MarketBrowse.FilterTravel(travel, marketDestination);
            var prices = new Dictionary<string, IReadOnlyDictionary<string, TradePlanner.Price>>();
            foreach (var stop in stops) prices.TryAdd(stop.MarketId, stop.Prices);
            IReadOnlyDictionary<string, TradePlanner.Price> destinationPrices = null;
            if (marketDestination != null) prices.TryGetValue(marketDestination, out destinationPrices);
            var deals = new List<MarketBrowse.Deal>();
            foreach (var product in products)
            {
                if (marketDestination != null && !MarketBrowse.HasResalePrice(product, destinationPrices)) continue;
                deals.Add(new MarketBrowse.Deal(product, MarketBrowse.Best(product,
                    MarketBrowse.Compare(product, filteredTravel, prices, local))));
            }
            deals = MarketBrowse.RankDeals(deals).ToList();

            var selected = deals.Find(deal => deal.Product.Id == selectedMarketGoods).Product;
            bool missingSelection = selectedMarketGoods != null && selected.Id == null;
            if (missingSelection) SelectMarketGoods(null);
            var resales = selected.Id == null ? new List<MarketBrowse.Resale>() :
                MarketBrowse.Order(MarketBrowse.Compare(selected, filteredTravel, prices, local), marketSort, marketSortAscending).ToList();
            bool dealsChanged = displayedDeals == null || !displayedDeals.SequenceEqual(deals);
            bool selectionChanged = displayedMarketGoods != selectedMarketGoods;
            if (dealsChanged || selectionChanged) RenderMarketProducts(deals);
            if (dealsChanged || selectionChanged || marketDetailNeedsLayout ||
                displayedResales == null || !displayedResales.SequenceEqual(resales))
            {
                if (selected.Id == null) RenderBestDeals(deals);
                else RenderMarketProduct(selected, resales);
            }
            displayedDeals = deals;
            displayedResales = resales;
            displayedMarketGoods = selectedMarketGoods;
            marketDetailNeedsLayout = false;
            marketSummary.text = selected.Id != null
                ? (resales.Count == 0 ? "No resale stops on the pending route." : "Route resale prices · Last seen") :
                deals.Count == 0 ? marketDestination == null ? "No stocked goods in the local market." :
                    "No recorded resale prices here for goods in local stock." :
                deals.Any(deal => deal.Best?.MarginPerSlot > 0) ? "Best Deals · Ranked by profit per cargo slot" :
                "No supported resale deals on the pending route.";
        }
        catch (Exception error)
        {
            ReportInterfaceReadError("reading enhanced market", error);
            ClearMarketRows(marketProducts);
            ClearMarketRows(marketDetails);
            displayedDeals = null;
            marketSummary.text = "Local market data is unavailable.";
        }
    }

    /**
        <summary>Reads the local stock, quote and feasible purchase quantities used by the market comparison.</summary>
    */
    private List<MarketBrowse.Product> ReadMarketProducts(int cash, CargoSpace space,
        Dictionary<string, TradePlanner.Price> livePrices)
    {
        var stock = new List<MarketBrowse.Product>();
        var seen = new HashSet<string>();
        var node = caravan.curNode;
        PrepareLotPrices(node.GetUID(), Calendar.Instance?.DayStamp ?? -1);
        // The current node's existing ordinary rows provide stock without refreshing or generating any remote market.
        var products = node?.products;
        bool wholesale = MarketUI.massTrade;
        var market = wholesale ? BaseUIEx.MarketUI : null;
        if (wholesale && market == null) return stock;
        for (int i = 0; products != null && i < products.Count; i++)
        {
            var product = products[i];
            var goods = product?.goods;
            if (goods == null || product.category != MarketCategory.Cargo) continue;
            string id = goods.GetID();
            if (string.IsNullOrEmpty(id)) continue;
            bool tabula = tradeTab == TradeTab.Tabula;
            bool supplies = goods.IsSupply();
            bool canSell = tabula && MarketUI.IsSellEnabled(product);
            bool includeStock = (product.qty > 0 || (tabula && supplies)) && seen.Add(id);
            if (!canSell && !includeStock) continue;
            var quote = wholesale ? ReadWholesaleUnitQuote(market, product, goods) : product;
            if (quote == null) continue;
            if (canSell && quote.sellPrice > 0) livePrices.TryAdd(id, new TradePlanner.Price(quote.sellPrice, 0));
            if (!includeStock) continue;
            var row = new MarketBrowse.Product(id, goods.GetName(), product.qty, goods.qtyPerSlot,
                Math.Max(0, quote.buyPrice), 0, supplies);
            if (!supplies)
                row = row with { LotPrices = ReadLotPrices(node, product, goods, row) };
            stock.Add(row);
        }

        for (int i = 0; i < stock.Count; i++)
        {
            var product = stock[i];
            space.PartialRoom.TryGetValue(product.Id, out int room);
            int capacity = MarketBrowse.SuggestedLot(product.Stock, product.StackSize, 1, int.MaxValue, space.Free, room);
            int available = product.AffordableQuantity(capacity, cash);
            stock[i] = product with { BuyQuantity = available };
        }
        return stock;
    }

    /**
        <summary>Reads the native single-unit quote without changing the displayed market row or its trade mode.</summary>
    */
    private MarketProduct ReadWholesaleUnitQuote(MarketUI market, MarketProduct product, Goods goods)
    {
        try
        {
            // Wholesale prices can cover a partial lot. Ask for the ordinary quote on a detached row.
            var quote = new MarketProduct(product.category, goods, product.qty, product.defQtyRange,
                product.defMarketRange, product.buyPrice, product.sellPrice, product.normalizedPrice);
            market.UpdateGoodsPrice(quote, int.MaxValue, true, false);
            return quote;
        }
        catch (Exception error)
        {
            ReportInterfaceReadError("pricing wholesale cargo per unit", error);
            return null;
        }
    }

    private void RenderMarketProducts(List<MarketBrowse.Deal> deals)
    {
        bool fromTop = resetTradeScroll || displayedDeals == null || marketProducts.anchoredPosition.y <= 0;
        float scroll = fromTop ? 1 : marketProductScroll.verticalNormalizedPosition;
        ClearMarketRows(marketProducts);
        marketProducts.sizeDelta = new Vector2(0, deals.Count * TradeRowHeight);
        for (int i = 0; i < deals.Count; i++)
        {
            var product = deals[i].Product;
            var row = Button(marketProducts, product.Name, () => SelectMarketGoods(product.Id));
            Place(row, 0, 1, 1, 1, 0, -(i + 1) * TradeRowHeight + 3, 0, -i * TradeRowHeight);
            if (selectedMarketGoods == product.Id)
            {
                var button = row.GetComponent<Button>();
                var colors = button.colors;
                colors.normalColor = Amber;
                button.colors = colors;
            }
            DrawMarketIcon(row, product, 31, 5);
            MarketText(row, product.Name, Paper, 0, 1, .49f, 1, 42);
            DrawMarketStock(row, product, 0, 1, 0, .51f, 42, Paper);
        }
        if (fromTop) ScrollToTop(marketProductScroll);
        else marketProductScroll.verticalNormalizedPosition = scroll;
    }

    private void RenderBestDeals(List<MarketBrowse.Deal> deals)
    {
        ClearMarketRows(marketDetails);
        var best = deals.Where(deal => deal.Best?.MarginPerSlot > 0).ToList();
        marketDetails.sizeDelta = new Vector2(0, 38 + best.Count * 64);
        var headings = MarketRow(marketDetails, "Best deal headings", 0, 34);
        MarketText(headings, "Goods / stock", Muted, 0, .28f);
        MarketText(headings, "Resale destination", Muted, .28f, .52f);
        MarketText(headings, "Est. margin / slot", Muted, .52f, .68f);
        for (int i = 0; i < best.Count; i++)
        {
            var product = best[i].Product;
            var resale = best[i].Best.Value;
            var row = MarketRow(marketDetails, "Best deal", 38 + i * 64, 62);
            DrawMarketIcon(row, product, 34, 6);
            MarketText(row, product.Name, Ink, 0, .28f, .52f, 1, 47);
            DrawMarketStock(row, product, 0, .27f, 0, .52f, 47, Blue);
            MarketText(row, SettlementName(resale.Travel.Market), Blue, .28f, .52f, .52f, 1);
            string timing = resale.Travel.Days is int days && resale.Age is int age
                ? $"~{days}d travel · ~{(long)age + days}d-old price on arrival"
                : FormatMarketDistance(resale.Travel);
            MarketText(row, timing, Muted, .28f, .52f, 0, .52f);
            DrawResaleMargin(row, product, resale, .52f, .68f);
            MarketBuyButtons(row, product, .68f, .90f);
            var more = Button(row, "View more", () => SelectMarketGoods(product.Id));
            Place(more, .90f, .5f, 1, .5f, 3, -15, -5, 15);
            Place(Label(more, "View more", 14, Paper, TextAnchor.MiddleCenter).rectTransform, 0, 0, 1, 1);
        }
        RestoreMarketDetailScroll();
    }

    /**
        <summary>Displays the selected good's resale destinations, quote age and actual available lot margins.</summary>
    */
    private void RenderMarketProduct(MarketBrowse.Product product, List<MarketBrowse.Resale> resales)
    {
        ClearMarketRows(marketDetails);
        marketDetails.sizeDelta = new Vector2(0, 96 + resales.Count * 53);
        var header = MarketRow(marketDetails, "Selected product", 0, 53);
        DrawMarketIcon(header, product, 34, 6);
        MarketText(header, product.Name, Ink, 0, .42f, .50f, 1, 47);
        DrawMarketStock(header, product, 0, .42f, 0, .50f, 47, Blue);
        string cost = product.BuyPrice > 0 ? $"{FormatProjectedCash(product.BuyPrice)} / unit" : "Buy price unavailable";
        MarketText(header, cost, Ink, .42f, .78f, .50f, 1);
        if (product.BuyPrice > 0 && product.StackSize > 0)
            MarketText(header, $"{FormatProjectedCash(product.PurchaseCost(product.StackSize))} / stack",
                Muted, .42f, .78f, 0, .50f);
        MarketBuyButtons(header, product, .75f, 1);

        var headings = MarketRow(marketDetails, "Resale headings", 57, 34);
        MarketText(headings, "Settlement", Muted, 0, .25f);
        MarketSortButton(headings, "Sell price", MarketBrowse.Sort.Price, .25f, .50f);
        MarketSortButton(headings, "Est. margin / slot", MarketBrowse.Sort.Margin, .50f, .70f);
        MarketSortButton(headings, "Distance", MarketBrowse.Sort.Distance, .70f, 1);
        for (int i = 0; i < resales.Count; i++)
        {
            var resale = resales[i];
            var row = MarketRow(marketDetails, "Resale destination", 96 + i * 53, 51);
            MarketText(row, SettlementName(resale.Travel.Market), Blue, 0, .25f, .50f, 1);
            MarketText(row, resale.Age.HasValue ? (resale.Age == 0 ? "Seen today" : $"Seen {resale.Age}d ago") : "No price history",
                Muted, 0, .25f, 0, .50f);
            MarketText(row, resale.UnitPrice is int price ? $"{FormatProjectedCash(price)} / unit" : "Unknown",
                Ink, .25f, .50f, .50f, 1);
            if (resale.UnitPrice is int unitPrice && product.StackSize > 0)
                MarketText(row, $"{FormatProjectedCash((long)unitPrice * product.StackSize)} / stack", Muted, .25f, .50f, 0, .50f);
            DrawResaleMargin(row, product, resale, .50f, .70f);
            MarketText(row, FormatMarketDistance(resale.Travel), Ink, .70f, 1);
        }
        RestoreMarketDetailScroll();
    }

    private void DrawResaleMargin(RectTransform row, MarketBrowse.Product product, MarketBrowse.Resale resale,
        float left, float right)
    {
        if (resale.MarginPerSlot is not long margin)
        {
            MarketText(row, "—", Muted, left, right);
            return;
        }
        Color color = margin > 0 ? Green : margin < 0 ? Red : Muted;
        string value = FormatMarketMargin(margin);
        if (product.UnitsForOneSlot == product.StackSize)
        {
            MarketStackText(row, $"{value} / 1", color, left, right, 0, 1, false);
            return;
        }

        string units = product.Stock == 1 ? "1 unit" : $"{product.Stock} units";
        MarketText(row, $"{value} / {units}", color, left, right, .5f, 1);
        long fullStackMargin = (resale.UnitPrice.Value - (long)product.BuyPrice) * product.StackSize;
        MarketStackText(row, $"{FormatMarketMargin(fullStackMargin)} / 1", Muted, left, right, 0, .5f, false);
    }

    private void MarketBuyButtons(RectTransform row, MarketBrowse.Product product, float left, float right)
    {
        if (product.UnitsForOneSlot <= 0) return;
        float middle = (left + right) / 2;
        MarketBuyButton(row, product, product.UnitsForOneSlot, left, middle);
        if (product.SecondBuyQuantity > 0)
            MarketBuyButton(row, product, product.SecondBuyQuantity, middle, right);
    }

    private void MarketBuyButton(RectTransform row, MarketBrowse.Product product, int quantity, float left, float right)
    {
        string title = $"Buy {MarketBrowse.StackLabel(quantity, product.StackSize)}";
        var buy = Button(row, title, product.CanBuy(quantity) ? () => ReviewMarketBuy(product, quantity) : null);
        Place(buy, left, .5f, right, .5f, 3, -15, -3, 15);
        MarketStackText(buy, title, Paper, 0, 1, 0, 1, true);
    }

    private void ReviewMarketBuy(MarketBrowse.Product product, int quantity)
    {
        if (!product.CanBuy(quantity) || !CanActAt(browsedMarket) || !CanBrowseMarket() || TradeRefreshInProgress) return;
        BeginDirectBuy(browsedMarket, product, quantity);
    }

    private void ShowBuyReview(string market, MarketBrowse.Product product, int quantity)
    {
        string lot = $"{quantity} units · Est. {FormatProjectedCash(product.PurchaseCost(quantity))}";
        caravan.OpenVagrusMessageBoxUI($"{product.Name}\n{lot}\nChoose the quantity in the game market.",
            "Open market", "Cancel", (Il2CppSystem.Action)(() => pendingMarketReview = market));
    }

    private void MarketSortButton(RectTransform row, string label, MarketBrowse.Sort sort, float left, float right)
    {
        string marker = sort == marketSort ? (marketSortAscending ? " ↑" : " ↓") : "";
        var button = Button(row, label, () => SortMarketDetails(sort));
        Place(button, left, 0, right, 1, 3, 2, -3, -2);
        FillLabel(button, label + marker);
    }

    private RectTransform MarketRow(RectTransform parent, string name, int top, int height)
    {
        var row = OutlinedRow(parent, name);
        Place(row, 0, 1, 1, 1, 0, -top - height, 0, -top);
        return row;
    }

    private void MarketText(RectTransform row, string value, Color color, float left, float right,
        float bottom = 0, float top = 1, int inset = 8)
    {
        var text = Label(row, value, 15, color);
        text.enableAutoSizing = true;
        text.fontSizeMin = 10;
        text.fontSizeMax = 15;
        Place(text.rectTransform, left, bottom, right, top, inset, 1, -5, -1);
    }

    private void MarketStackText(RectTransform row, string value, Color color, float left, float right,
        float bottom, float top, bool centered)
    {
        var cell = Rect("Stack amount", row);
        Place(cell, left, bottom, right, top, centered ? 0 : 8, 0, -4, 0);
        var layout = cell.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.childAlignment = centered ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.spacing = 3;
        var label = Label(cell, stackIconTexture == null ? value + " st" : value, 14, color);
        label.rectTransform.sizeDelta = new Vector2(0, 20);
        if (stackIconTexture == null) return;
        var cube = InlineSprite(cell, "Stack icon", 13);
        Place(cube.rectTransform, 0, 0, 1, 1);
        cube.texture = stackIconTexture;
        cube.enabled = true;
    }

    private void DrawMarketIcon(RectTransform row, MarketBrowse.Product product, int size, int inset)
    {
        var area = Rect("Product artwork", row);
        Place(area, 0, .5f, 0, .5f, inset, -size / 2f, inset + size, size / 2f);
        LoadGoodsIcon(null, Rect("Product icon", area).gameObject.AddComponent<RawImage>(), product.Name, product.Id, size);
    }

    private void DrawMarketStock(RectTransform row, MarketBrowse.Product product, float left, float right,
        float bottom, float top, int inset, Color color)
    {
        var stock = Rect("Local stock", row);
        Place(stock, left, bottom, right, top, inset, 0, -4);
        var layout = stock.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.spacing = 2;
        void StockLabel(string value)
        {
            var label = Label(stock, value, 13, color);
            label.overflowMode = TextOverflowModes.Overflow;
            label.rectTransform.sizeDelta = new Vector2(0, 24);
        }
        if (product.StackSize <= 0) { StockLabel($"{product.Stock} units"); return; }
        StockLabel($"{product.Stock} units ({StackCount(product.Stock, product.StackSize)}");
        if (stackIconTexture == null) StockLabel("st");
        else
        {
            var cube = InlineSprite(stock, "Stack icon", 12);
            Place(cube.rectTransform, 0, 0, 1, 1);
            cube.texture = stackIconTexture;
            cube.enabled = true;
        }
        StockLabel(")");
    }

    private static string FormatMarketDistance(MarketBrowse.Travel travel) =>
        $"{travel.Stops} stops · {travel.Movement?.ToString() ?? "—"} MP · " +
        (travel.Days is int days ? $"~{days}d" : "Unknown ETA");

    private string FormatMarketMargin(long margin) =>
        (margin < 0 ? "−" : margin > 0 ? "+" : "") + FormatProjectedCash(Math.Abs(margin));

    private static void ClearMarketRows(RectTransform rows)
    {
        for (int i = rows.childCount - 1; i >= 0; i--)
        {
            var child = rows.GetChild(i).gameObject;
            child.SetActive(false);
            UnityEngine.Object.Destroy(child);
        }
        rows.sizeDelta = Vector2.zero;
    }

    private void RestoreMarketDetailScroll()
    {
        if (marketDetailNeedsLayout || displayedMarketGoods != selectedMarketGoods)
        {
            Canvas.ForceUpdateCanvases();
            ScrollToTop(marketDetailScroll);
        }
    }
}
