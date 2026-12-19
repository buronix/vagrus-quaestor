using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private const string AllMarketDestinations = "Full Cursus";
    private string marketDestination;
    private string[] marketDestinations = Array.Empty<string>();
    private TMP_Text marketDestinationLabel;
    private RectTransform marketDestinationPicker;

    private void BuildMarketDestinationFilter(RectTransform sidebar)
    {
        var button = Button(sidebar, "Resale destination", OpenMarketDestinationPicker);
        Place(button, 0, 1, 1, 1, 0, -70, -13, -40);
        marketDestinationLabel = Label(button, AllMarketDestinations, 15, Paper);
        Place(marketDestinationLabel.rectTransform, 0, 0, 1, 1, 9, 0, -25, 0);
        Place(Label(button, "▾", 15, Paper, TextAnchor.MiddleCenter).rectTransform, 1, 0, 1, 1, -24, 0, -3, 0);
    }

    /**
        <summary>Rebuilds available destination filters from the active itinerary and clears invalid selections.</summary>
    */
    private void RefreshMarketDestinations(IReadOnlyList<MarketBrowse.Travel> travel, string local)
    {
        var destinations = MarketBrowse.Destinations(travel, local).ToArray();
        if (!marketDestinations.SequenceEqual(destinations))
        {
            marketDestinations = destinations;
            CloseMarketDestinationPicker();
        }
        if (marketDestination != null && !marketDestinations.Contains(marketDestination))
            SetMarketDestination(null);
        marketDestinationLabel.text = MarketDestinationName(marketDestination);
    }

    private string MarketDestinationName(string destination) =>
        destination == null ? AllMarketDestinations : SettlementName(destination);

    /**
        <summary>Changes the resale filter and requests a fresh market view.</summary>
    */
    private void SetMarketDestination(string destination)
    {
        CloseMarketDestinationPicker();
        if (marketDestination == destination) return;
        marketDestination = destination;
        marketDestinationLabel.text = MarketDestinationName(destination);
        displayedDeals = null;
        marketDetailNeedsLayout = true;
        nextTradeRefresh = 0;
    }

    private void OpenMarketDestinationPicker()
    {
        if (TradeRefreshInProgress || !CanActAt(browsedMarket)) return;
        CloseMarketDestinationPicker();
        const int rowHeight = 30;
        int rows = marketDestinations.Length + 1;
        int panelHeight = Math.Min(8, rows) * rowHeight + 8;
        marketDestinationPicker = Rect("Market destination picker", marketPage);
        Place(marketDestinationPicker, 0, 0, 1, 1);
        var dismiss = Button(marketDestinationPicker, "Dismiss destination picker", CloseMarketDestinationPicker);
        Place(dismiss, 0, 0, 1, 1);
        dismiss.GetComponent<Image>().color = Color.clear;

        var panel = Surface(marketDestinationPicker, "Resale destinations", Panel);
        float height = Mathf.Min(panelHeight, marketPage.rect.height - 74);
        Place(panel, 0, 1, .30f, 1, 0, -72 - height, -2, -72);
        DrawOutline(panel, Muted, 1);
        var list = Scroll(panel, 4, 4, rows * rowHeight, out var scroll);
        for (int i = 0; i < rows; i++)
        {
            string destination = i == 0 ? null : marketDestinations[i - 1];
            string label = MarketDestinationName(destination);
            var option = Button(list, label, () => SetMarketDestination(destination));
            Place(option, 0, 1, 1, 1, 0, -(i + 1) * rowHeight + 2, 0, -i * rowHeight);
            if (destination == marketDestination)
            {
                var button = option.GetComponent<Button>();
                var colors = button.colors;
                colors.normalColor = Amber;
                button.colors = colors;
            }
            Place(Label(option, label, 15, Paper).rectTransform, 0, 0, 1, 1, 8, 0, -5, 0);
        }
        Canvas.ForceUpdateCanvases();
        ScrollToTop(scroll);
    }

    private void CloseMarketDestinationPicker()
    {
        if (marketDestinationPicker == null) return;
        SetVisible(marketDestinationPicker, false);
        UnityEngine.Object.Destroy(marketDestinationPicker.gameObject);
        marketDestinationPicker = null;
    }
}
