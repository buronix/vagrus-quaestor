using UnityEngine;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private enum TradeTab { Missions, FactionMissions, Market, Tabula, Conciliator }

    private TradeTab tradeTab = TradeTab.Tabula;
    private RectTransform tabulaPage;
    private readonly Button[] tradeTabButtons = new Button[4];
    private RectTransform conciliatorTab;

    private void BuildTradeTabs(RectTransform window)
    {
        var tabs = Rect("Quaestorium tabs", window);
        Place(tabs, 1, 1, 1, 1, -495, -84, -16, -52);
        conciliatorTab = Button(window, "Conciliator", () => SelectTradeTab(TradeTab.Conciliator));
        var conciliatorLabel = Label(conciliatorTab, "Conciliator", 18, Paper, TextAnchor.MiddleCenter);
        float width = Mathf.Ceil(conciliatorLabel.GetPreferredValues("Conciliator").x) + 32;
        Place(conciliatorTab, 1, 1, 1, 1, -499 - width, -84, -499, -52);
        Place(conciliatorLabel.rectTransform, 0, 0, 1, 1);
        SetVisible(conciliatorTab, false);
        string[] labels = { "Missions", "Faction Missions", "Market", "Tabula" };
        float[] edges = { 0, .23f, .58f, .79f, 1 };
        for (int i = 0; i < labels.Length; i++)
        {
            var tab = (TradeTab)i;
            var button = Button(tabs, labels[i], () => SelectTradeTab(tab));
            Place(button, edges[i], 0, edges[i + 1], 1, i == 0 ? 0 : 4, 0);
            FillLabel(button, labels[i]);
            tradeTabButtons[i] = button.GetComponent<Button>();
        }
    }

    private bool CanBrowseMarket() => CurrentActionMarket() != null && caravan.curNode.HasLocalMarket() &&
        caravan.curNode.IsMarketEnabled();

    private bool CanShowFactionMissions()
    {
        if (CurrentActionMarket() != null) return true;
        var tasks = caravan?.taskHolder?.instances;
        for (int i = 0; tasks != null && i < tasks.Count; i++)
        {
            if (IsActiveFactionMission(tasks[i])) return true;
        }
        return false;
    }

    private static bool IsActiveFactionMission(TaskInstance task) =>
        task != null && task.faction != null && task.IsTradeTask() &&
        task.status is TaskStatus.Assigned or TaskStatus.PrepReady or TaskStatus.Ready;

    /**
        <summary>Changes the active trade page only when the required market or faction board is usable.</summary>
    */
    private void SelectTradeTab(TradeTab tab)
    {
        if (TradeRefreshInProgress || tab == tradeTab ||
            (tab == TradeTab.Conciliator && !ReadMenuToggle(ConciliatorSetting)) ||
            (tab == TradeTab.Market && !CanBrowseMarket()) ||
            (tab == TradeTab.FactionMissions && !CanShowFactionMissions())) return;
        ClearMissionsReturn();
        SetTradeTab(tab);
        if (tab == TradeTab.FactionMissions) ShowLocalOffers();
        if (tab == TradeTab.Market) PrepareLocalMarket();
        nextTradeRefresh = 0;
    }

    private void SetTradeTab(TradeTab tab)
    {
        resetTradeScroll |= tradeTab != tab;
        tradeTab = tab;
        if (tab == TradeTab.Missions)
        {
            nextMissionsRefresh = 0;
            missionObjectiveText = null;
            missionRegionText = null;
        }
        if (tab == TradeTab.Conciliator && conciliatorStatus != null) conciliatorStatus.text = "";
        if (tab != TradeTab.Tabula) PauseCircuitSearch();
        if (tab != TradeTab.Market) CloseMarketDestinationPicker();
        if (tab != TradeTab.FactionMissions) CloseLocalOffers();
        if (tabulaPage == null) return;
        SetVisible(tabulaPage, tab == TradeTab.Tabula);
        SetVisible(localOffers, tab == TradeTab.FactionMissions);
        SetVisible(marketPage, tab == TradeTab.Market);
        SetVisible(missionsPage, tab == TradeTab.Missions);
        SetVisible(conciliatorPage, tab == TradeTab.Conciliator);
    }

    /**
        <summary>Updates tab visibility and availability from the currently observed campaign state.</summary>
    */
    private void RefreshTradeTabs()
    {
        bool market = CanBrowseMarket();
        bool factions = CanShowFactionMissions();
        bool conciliator = ReadMenuToggle(ConciliatorSetting);
        if (!market && browsedMarket != null) ClearMarketBrowse();
        if (!conciliator && tradeTab == TradeTab.Conciliator) CloseRouteDialogs();
        if ((!market && tradeTab == TradeTab.Market) || (!factions && tradeTab == TradeTab.FactionMissions) ||
            (!conciliator && tradeTab == TradeTab.Conciliator))
            SetTradeTab(TradeTab.Tabula);
        SetVisible(conciliatorTab, conciliator);
        if (conciliator) UpdateTradeTabColor(conciliatorTab.GetComponent<Button>(), TradeTab.Conciliator);
        for (int i = 0; i < tradeTabButtons.Length; i++)
        {
            var tab = (TradeTab)i;
            var button = tradeTabButtons[i];
            button.interactable = tab switch
            {
                TradeTab.Market => market,
                TradeTab.FactionMissions => factions,
                _ => true
            };
            UpdateTradeTabColor(button, tab);
        }
    }

    private void UpdateTradeTabColor(Button button, TradeTab tab)
    {
        var colors = button.colors;
        Color normal = tab == tradeTab ? Amber : new Color(.30f, .24f, .17f);
        if (colors.normalColor == normal) return;
        colors.normalColor = normal;
        colors.selectedColor = normal;
        button.colors = colors;
    }
}
