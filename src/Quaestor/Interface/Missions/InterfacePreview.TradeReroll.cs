using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private RectTransform tradeOfferRefresh;
    private TMP_Text tradeOfferRefreshLabel;
    private TMP_Text tradeOfferRefreshGlyph;
    private Image tradeOfferRefreshIcon;
    private ButtonUI tradeOfferIconSource;
    private (string Market, int EnabledDay, float Expires)? pendingTradeOfferRefresh;

    private void BuildTradeOfferRefresh()
    {
        tradeOfferRefresh = Button(localOffers, "Refresh trade offers", ClickTradeOfferRefresh);
        Place(tradeOfferRefresh, 1, 1, 1, 1, -116, -27, -16, -3);
        var button = tradeOfferRefresh.GetComponent<Button>();
        var colors = button.colors;
        colors.normalColor = new Color(.32f, .20f, .39f);
        colors.highlightedColor = new Color(.42f, .27f, .50f);
        colors.pressedColor = new Color(.27f, .16f, .33f);
        colors.selectedColor = colors.normalColor;
        colors.disabledColor = new Color(.33f, .24f, .39f, .60f);
        button.colors = colors;

        var violet = new Color(.79f, .53f, .94f);
        tradeOfferRefreshIcon = Rect("Native trade icon", tradeOfferRefresh).gameObject.AddComponent<Image>();
        Place(tradeOfferRefreshIcon.rectTransform, 0, .5f, 0, .5f, 6, -8, 22, 8);
        tradeOfferRefreshIcon.color = violet;
        tradeOfferRefreshIcon.preserveAspect = true;
        tradeOfferRefreshIcon.raycastTarget = false;
        tradeOfferRefreshIcon.enabled = false;
        tradeOfferRefreshGlyph = Label(tradeOfferRefresh, "", 17, violet, TextAnchor.MiddleCenter);
        Place(tradeOfferRefreshGlyph.rectTransform, 0, 0, 0, 1, 4, 0, 24, 0);
        tradeOfferRefreshGlyph.tintAllSprites = true;
        tradeOfferRefreshLabel = Label(tradeOfferRefresh, "Refresh", 13, Paper, TextAnchor.MiddleCenter);
        SetVisible(tradeOfferRefresh, false);
    }

    /**
        <summary>Mirrors the native Resourcefulness refresh availability and cooldown.</summary>
    */
    private void RefreshTradeOfferButton(FactionUI board)
    {
        bool visible = board != null && board.IsTradeRefreshButtonVisible();
        SetVisible(tradeOfferRefresh, visible);
        Place(factionSlotStatus.rectTransform, .54f, 1, 1, 1, 8, -30, visible ? -124 : -16, 0);
        if (!visible) return;
        RefreshTradeOfferIcon(board);
        var reason = board.IsTradeRefreshButtonEnabled();
        tradeOfferRefresh.GetComponent<Button>().interactable =
            reason == RefreshReason.Available && pendingTradeOfferRefresh == null && !TradeRefreshInProgress;
        tradeOfferRefreshLabel.text = reason switch
        {
            RefreshReason.RFCost => "Need points",
            RefreshReason.Freq => $"In {Math.Max(0, board.GetTradeRefreshRemainingDays())}d",
            RefreshReason.Perk => "Needs perk",
            _ => "Refresh"
        };
    }

    private void RefreshTradeOfferIcon(FactionUI board)
    {
        var source = board.btnTradeRefresh;
        if (source != null && tradeOfferIconSource == source) return;

        // The native trade filter uses the same symbol and can lend its artwork while the refresh button is disabled.
        var filter = board.btnTradeFilter;
        var title = source?.tmTitle;
        string glyph = TradeOfferGlyph(title?.text) ?? TradeOfferGlyph(source?.title);
        if (glyph == null)
        {
            title = filter?.tmTitle;
            glyph = TradeOfferGlyph(title?.text) ?? TradeOfferGlyph(filter?.title);
        }

        if (glyph != null && title != null)
        {
            if (title.font != null) tradeOfferRefreshGlyph.font = title.font;
            tradeOfferRefreshGlyph.spriteAsset = title.spriteAsset;
        }
        tradeOfferRefreshGlyph.text = glyph ?? "";
        var nativeImage = source?.imgNormal ?? filter?.imgNormal;
        tradeOfferRefreshIcon.sprite = glyph == null ? nativeImage?.overrideSprite : null;
        tradeOfferRefreshIcon.enabled = tradeOfferRefreshIcon.sprite != null;
        bool hasIcon = glyph != null || tradeOfferRefreshIcon.enabled;
        Place(tradeOfferRefreshLabel.rectTransform, 0, 0, 1, 1, hasIcon ? 26 : 4, 0, -6, 0);
        if (hasIcon) tradeOfferIconSource = source;
    }

    private static string TradeOfferGlyph(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        int start = title.IndexOf("<sprite", StringComparison.OrdinalIgnoreCase);
        int end = start < 0 ? -1 : title.IndexOf('>', start);
        if (end > start) return title.Substring(start, end - start + 1);
        string glyph = title.Trim();
        return glyph.Length == 1 && !char.IsLetterOrDigit(glyph[0]) ? glyph : null;
    }

    /**
        <summary>Invokes the native contract refresh through the live faction board when it is available.</summary>
    */
    private void ClickTradeOfferRefresh()
    {
        string market = localOfferMarket;
        if (!CanActAt(market) || tradeTab != TradeTab.FactionMissions ||
            pendingTradeOfferRefresh != null || TradeRefreshInProgress || !HasFactionBoard(FactionCategory.Available)) return;
        try
        {
            var board = BaseUIEx.FactionUI;
            // The native button owns confirmation, cost, cooldown and generation of trade offers.
            if (!board.IsTradeRefreshButtonVisible() || board.IsTradeRefreshButtonEnabled() != RefreshReason.Available) return;
            pendingTradeOfferRefresh = (market, FactionUI.tradeRefreshEnabledDay, Time.unscaledTime + 2);
            board.ButtonTradeRefresh();
            PollTradeOfferRefresh();
            nextTradeRefresh = 0;
        }
        catch (Exception error)
        {
            pendingTradeOfferRefresh = null;
            ReportInterfaceReadError("refreshing local faction offers", error);
        }
    }

    /**
        <summary>Detects completion of the native refresh and updates the mission board and Tabula.</summary>
    */
    private void PollTradeOfferRefresh()
    {
        if (pendingTradeOfferRefresh is not { } pending) return;
        if (CurrentActionMarket() == pending.Market && FactionUI.tradeRefreshEnabledDay != pending.EnabledDay)
        {
            pendingTradeOfferRefresh = null;
            ForgetCircuit();
            displayedTradeRows = null;
            displayedLocalOffers = null;
            nextTradeRefresh = 0;
            return;
        }
        if (Time.unscaledTime >= pending.Expires || CurrentActionMarket() != pending.Market)
        {
            pendingTradeOfferRefresh = null;
            nextTradeRefresh = 0;
        }
    }
}
