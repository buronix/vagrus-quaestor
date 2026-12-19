using UnityEngine;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private enum TradeTab { Missions, FactionMissions, Market, Tabula }

    private TradeTab tradeTab = TradeTab.Tabula;
    private RectTransform tabulaPage;
    private readonly Button[] tradeTabButtons = new Button[4];

    private void BuildTradeTabs(RectTransform window)
    {
        var tabs = Rect("Quaestorium tabs", window);
        Place(tabs, 1, 1, 1, 1, -495, -84, -16, -52);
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
        if (tab != TradeTab.Tabula) PauseCircuitSearch();
        if (tab != TradeTab.Market) CloseMarketDestinationPicker();
        if (tab != TradeTab.FactionMissions) CloseLocalOffers();
        if (tabulaPage == null) return;
        SetVisible(tabulaPage, tab == TradeTab.Tabula);
        SetVisible(localOffers, tab == TradeTab.FactionMissions);
        SetVisible(marketPage, tab == TradeTab.Market);
        SetVisible(missionsPage, tab == TradeTab.Missions);
    }

    /**
        <summary>Updates tab visibility and availability from the currently observed campaign state.</summary>
    */
    private void RefreshTradeTabs()
    {
        bool market = CanBrowseMarket();
        bool factions = CanShowFactionMissions();
        if (!market && browsedMarket != null) ClearMarketBrowse();
        if ((!market && tradeTab == TradeTab.Market) || (!factions && tradeTab == TradeTab.FactionMissions))
            SetTradeTab(TradeTab.Tabula);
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
            var colors = button.colors;
            Color normal = tab == tradeTab ? Amber : new Color(.30f, .24f, .17f);
            if (colors.normalColor == normal) continue;
            colors.normalColor = normal;
            colors.selectedColor = normal;
            button.colors = colors;
        }
    }
}
