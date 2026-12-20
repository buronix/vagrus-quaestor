using System;
using UnityEngine;
using Vagrus;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private string pendingMarketReview;
    private (string Market, IntPtr Instance, FactionCategory Category, float Expires)? pendingMissionAction;
    private bool missionTabRequested;

    private string CurrentActionMarket() =>
        caravan != null && caravan.InSettlement() ? caravan.curNode?.GetUID() : null;

    private bool CanActAt(string market) =>
        quaestoriumOpen && market != null && CurrentActionMarket() == market && !NativeModalIsOpen(caravan);

    private void CloseTradePlanForNativeUi()
    {
        quaestoriumOpen = false;
        CloseLocalOffers();
        displayedTradeRows = null;
        SetVisible(quaestorium, false);
    }

    private void OpenLocalTab(string market, MenuType tab)
    {
        if (!CanActAt(market)) return;
        try
        {
            if (tab == MenuType.Market && !caravan.curNode.IsMarketEnabled()) return;
            CloseTradePlanForNativeUi();
            if (!(tab == MenuType.Market ? BaseUIEx.IsOpenMarketUI : BaseUIEx.IsOpenFactionUI))
                caravan.OpenCaravanUI(true, tab);
        }
        catch (Exception error) { ReportInterfaceReadError($"opening local {tab}", error); }
    }

    private RectTransform LocalRowButton(RectTransform row, string label, Action click)
    {
        var button = Button(row, label, click);
        Place(button, Columns[1], 0, Columns[2], 1, 4, 7, -8, -7);
        return button;
    }

    private void ClickLocalSale(TradePlanner.TradeRow sale, string goodsName)
    {
        if (!CanActAt(sale.MarketId) || TradeRefreshInProgress) return;
        try
        {
            BeginDirectSale(sale, goodsName);
        }
        catch (Exception error) { ReportInterfaceReadError("starting a local sale", error); }
    }

    private void FinishMarketReview()
    {
        // The confirmation may run before the native message box closes.
        string market = pendingMarketReview;
        if (market == null) return;
        pendingMarketReview = null;
        OpenLocalTab(market, MenuType.Market);
    }

    private static bool HasFactionBoard(FactionCategory category) =>
        BaseUIEx.IsOpenFactionUI && BaseUIEx.FactionUI?.category == category;

    /**
        <summary>Starts acceptance of the selected faction offer using native mission controls.</summary>
    */
    private void BeginMissionAcceptance(string market, IntPtr instance)
    {
        if (!CanActAt(market) || TradeRefreshInProgress) return;
        try
        {
            nextTradeRefresh = 0;
            RefreshTradePlan();
            if (displayedTradeRows?.Exists(row => row.MarketId == market &&
                row.Accept is { Pending: null } offer && offer.Instance == instance) != true) return;
            QueueMissionAction(market, instance, FactionCategory.Available);
        }
        catch (Exception error)
        {
            pendingMissionAction = null;
            ReportInterfaceReadError("opening a recommended faction mission", error);
        }
    }

    private void QueueMissionAction(string market, IntPtr instance, FactionCategory category)
    {
        pendingMissionAction = (market, instance, category, Time.unscaledTime + 3);
        ShowTradeRefreshBlocker(mission: true);
        missionTabRequested = false;
        if (!BaseUIEx.IsOpenFactionUI) caravan.OpenCaravanUI(true, MenuType.Faction);
        nextTradeRefresh = 0;
    }

    /**
        <summary>Completes a queued mission interaction only when the corresponding native board and task are available.</summary>
    */
    private void FinishPendingMissionAction()
    {
        if (pendingMissionAction is not { } pending) return;
        bool factionDelivery = tradeTab == TradeTab.FactionMissions && pending.Category == FactionCategory.Active;
        if (!CanActAt(pending.Market) || Time.unscaledTime >= pending.Expires)
        {
            if (Time.unscaledTime >= pending.Expires)
                log.LogWarning($"QUAESTOR_LOCAL_ACTION board={pending.Category} market={pending.Market} action unavailable");
            pendingMissionAction = null;
            if (factionDelivery) FactionDeliveryUnavailable(pending.Instance);
            return;
        }
        try
        {
            if (HasFactionBoard(pending.Category))
            {
                // The tab can be visible before its data rows are ready. Retry on the normal refresh cadence.
                if (Time.unscaledTime < nextTradeRefresh) return;
                bool stillAvailable;
                if (factionDelivery)
                {
                    nextTradeRefresh = Time.unscaledTime + .15f;
                    stillAvailable = CanDeliverFactionMission(pending.Market, pending.Instance);
                }
                else
                {
                    RefreshTradePlan();
                    stillAvailable = displayedTradeRows?.Exists(row => row.MarketId == pending.Market &&
                        (pending.Category == FactionCategory.Available
                            ? row.Accept is { Pending: null } offer && offer.Instance == pending.Instance
                            : row.TurnIn is { FirstRow: true, Pending: null } delivery && delivery.Instance == pending.Instance)) == true;
                }
                if (!stillAvailable)
                {
                    pendingMissionAction = null;
                    if (factionDelivery) FactionDeliveryUnavailable(pending.Instance);
                    return;
                }
                if (DispatchTaskRow(pending.Market, pending.Instance, pending.Category))
                    pendingMissionAction = null;
            }
            else if (!missionTabRequested && BaseUIEx.IsOpenFactionUI && BaseUIEx.FactionUI != null)
            {
                missionTabRequested = true;
                if (pending.Category == FactionCategory.Available) BaseUIEx.FactionUI.ButtonAvailable(true);
                else BaseUIEx.FactionUI.ButtonActive(true);
            }
        }
        catch (Exception error)
        {
            pendingMissionAction = null;
            if (factionDelivery) EndFactionDeliveryBatch();
            ReportInterfaceReadError("opening a faction mission action", error);
        }
    }

    private void ClickLocalDelivery(string market, IntPtr instance)
    {
        if (!CanActAt(market) || TradeRefreshInProgress) return;
        try
        {
            // Prepare the Active board behind Quaestorium, then dispatch its exact local task row.
            QueueMissionAction(market, instance, FactionCategory.Active);
        }
        catch (Exception error)
        {
            pendingMissionAction = null;
            ReportInterfaceReadError("opening a local delivery", error);
        }
    }

    private bool DispatchTaskRow(string market, IntPtr instance, FactionCategory category)
    {
        if (!CanActAt(market) || !HasFactionBoard(category)) return false;
        var board = BaseUIEx.FactionUI;
        var tasks = board.FactionData;
        for (int i = 0; tasks != null && i < tasks.Count; i++)
        {
            var row = tasks[i]?.TryCast<TaskRowData>();
            var task = row?.taskInstance;
            if (task == null || task.Pointer != instance || !task.IsTradeTask()) continue;
            bool allowed = category == FactionCategory.Available
                ? IsEligibleLocalOffer(task, market) && board.CanTake(task)
                : row.buttonEnabled && task.destNode?.GetUID() == market && task.CanTurnIn() && board.CanTurnIn(task);
            if (!allowed) return false;
            TrackMissionAction(task, category);
            // A scrolled-out row can have no cell delegate. The board owns the action and current data index.
            log.LogInfo($"QUAESTOR_LOCAL_ACTION board={category} task={task.GetUID()} market={market}");
            if (row.takeAction != null) row.takeAction.Invoke(row.dataIndex);
            else board.TaskClick(row.dataIndex);
            return true;
        }
        return false;
    }
}
