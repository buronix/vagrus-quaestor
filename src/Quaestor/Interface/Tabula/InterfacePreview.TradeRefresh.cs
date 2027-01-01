using System;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private enum TabulaResult { Ready, Calculating, Unavailable }

    private RectTransform tabulaCalculation;
    private RectTransform tabulaCalculationIndicator;
    private RectTransform tabulaCalculationRetry;
    private TMP_Text tabulaCalculationMessage;

    private RectTransform tradeRefreshBlocker;
    private TMP_Text tradeRefreshMessage;
    private TaskInstance dispatchedAcceptance;
    private FactionCategory dispatchedMissionCategory;
    private bool? acceptanceResult;
    private float acceptanceRefreshDeadline;
    private bool resetTradeScroll;
    private bool TradeRefreshInProgress => pendingMissionAction.HasValue || dispatchedAcceptance != null ||
        pendingDirectSale.HasValue || directSale != null || pendingDirectBuy.HasValue || directBuy != null ||
        deliveryBatchMarket != null;

    private void InstallAcceptanceObserver(Harmony harmony)
    {
        try
        {
            var take = AccessTools.DeclaredMethod(typeof(TaskInstance), nameof(TaskInstance.Take), Type.EmptyTypes)
                ?? throw new MissingMethodException(nameof(TaskInstance), nameof(TaskInstance.Take));
            harmony.Patch(take, postfix: new HarmonyMethod(typeof(InterfacePreview), nameof(AfterMissionTaken)));
            var complete = AccessTools.DeclaredMethod(typeof(TaskInstance), nameof(TaskInstance.Complete), new[] { typeof(bool) })
                ?? throw new MissingMethodException(nameof(TaskInstance), nameof(TaskInstance.Complete));
            harmony.Patch(complete, postfix: new HarmonyMethod(typeof(InterfacePreview), nameof(AfterMissionCompleted)));
        }
        catch (Exception error) { ReportInterfaceReadError("observing mission acceptance", error); }
    }

    private static void AfterMissionTaken(TaskInstance __instance, bool __result)
    {
        var preview = active;
        if (preview?.dispatchedAcceptance == null || preview.dispatchedMissionCategory != FactionCategory.Available ||
            preview.dispatchedAcceptance.Pointer != __instance.Pointer) return;
        preview.acceptanceResult = __result;
        preview.acceptanceRefreshDeadline = Time.unscaledTime + .5f;
    }

    private static void AfterMissionCompleted(TaskInstance __instance)
    {
        var preview = active;
        if (preview?.dispatchedAcceptance == null || preview.dispatchedMissionCategory != FactionCategory.Active ||
            preview.dispatchedAcceptance.Pointer != __instance.Pointer) return;
        preview.acceptanceResult = __instance.status == TaskStatus.Completed;
        preview.acceptanceRefreshDeadline = Time.unscaledTime + .5f;
    }

    private void BuildTradeRefreshBlocker()
    {
        tradeRefreshBlocker = Surface(quaestorium, "Trade refresh blocker", new Color(.07f, .06f, .05f, .30f));
        Place(tradeRefreshBlocker, 0, 0, 1, 1);
        var message = Surface(tradeRefreshBlocker, "Trade refresh message", Panel, false);
        Place(message, .5f, .5f, .5f, .5f, -138, -27, 138, 27);
        tradeRefreshMessage = Label(message, "", 20, Ink, TextAnchor.MiddleCenter);
        Place(tradeRefreshMessage.rectTransform, 0, 0, 1, 1);
        SetVisible(tradeRefreshBlocker, false);
    }

    private void BuildTabulaCalculation()
    {
        tabulaCalculation = Rect("Tabula calculation", tabulaPage);
        Place(tabulaCalculation, .5f, .5f, .5f, .5f, -175, -58, 175, 58);
        var panel = Surface(tabulaCalculation, "Calculation panel", Panel, false);
        Place(panel, 0, 0, 1, 1);
        DrawOutline(panel, new Color(.49f, .37f, .24f, .42f), 1);
        tabulaCalculationIndicator = Surface(tabulaCalculation, "Calculation indicator", Blue, false);
        Place(tabulaCalculationIndicator, .5f, .5f, .5f, .5f, -7, 18, 7, 32);
        tabulaCalculationMessage = Label(tabulaCalculation, "", 20, Ink, TextAnchor.MiddleCenter);
        Place(tabulaCalculationMessage.rectTransform, 0, .35f, 1, .6f, 12, 0, -12, 0);
        tabulaCalculationRetry = Button(tabulaCalculation, "Retry", () =>
        {
            ForgetCircuit();
            nextTradeRefresh = 0;
            SetTabulaResult(TabulaResult.Calculating);
        });
        Place(tabulaCalculationRetry, .5f, 0, .5f, 0, -54, 6, 54, 35);
        FillLabel(tabulaCalculationRetry, "Retry");
        SetVisible(tabulaCalculation, false);
    }

    /**
        <summary>Publishes the latest completed plan and releases the calculation blocker.</summary>
    */
    private void SetTabulaResult(TabulaResult result)
    {
        bool ready = result == TabulaResult.Ready;
        bool calculating = result == TabulaResult.Calculating;
        if (traceTabulaTiming && calculating && tabulaCalculationShownAt == 0)
            tabulaCalculationShownAt = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!ready) tradeScroll.StopMovement();
        SetTabulaRowsVisible(ready);
        SetVisible(tabulaCalculation, !ready);
        SetVisible(tabulaCalculationIndicator, calculating);
        SetVisible(tabulaCalculationRetry, result == TabulaResult.Unavailable);
        if (ready) return;
        string message = calculating ? "Calculating trade plan…" : "Trade plan unavailable";
        if (tabulaCalculationMessage.text != message) tabulaCalculationMessage.text = message;
    }

    private void SetTabulaRowsVisible(bool visible)
    {
        // IL2CPP exposes Component.transform through a Transform wrapper. Activate the scroll object directly.
        var rows = tradeScroll.gameObject;
        if (rows.activeSelf != visible) rows.SetActive(visible);
        SetVisible(tradeStatus.rectTransform, visible);
    }

    private void ShowTradeRefreshBlocker(bool mission = false)
    {
        tradeScroll.StopMovement();
        localOfferScroll.StopMovement();
        if (tradeTab == TradeTab.Tabula && !mission)
        {
            SetTabulaRowsVisible(false);
            SetVisible(tabulaCalculation, false);
        }
        tradeRefreshMessage.text = deliveryBatchMarket != null ? "Turning in faction missions…" :
            mission ? "Confirming faction mission…" : "Updating trade plan…";
        SetVisible(tradeRefreshBlocker, true);
    }

    private void TrackMissionAction(TaskInstance task, FactionCategory category)
    {
        dispatchedAcceptance = task;
        dispatchedMissionCategory = category;
        acceptanceResult = null;
        acceptanceRefreshDeadline = Time.unscaledTime + 1;
        ShowTradeRefreshBlocker(mission: true);
    }

    /**
        <summary>Reconciles a native transaction or mission action with the expected plan before displaying updated rows.</summary>
    */
    private bool FinishTradeRefresh()
    {
        if (dispatchedAcceptance != null)
        {
            // A native confirmation or reward dialog may have opened during dispatch this frame.
            if (NativeModalIsOpen(caravan)) return false;
            // Native task callbacks can run before the cargo view is rebuilt.
            var cargo = caravan.cargo;
            bool cargoReady = cargo != null && !cargo._viewModelDirty && !cargo._viewModelNeedsRebuild;
            if (Time.unscaledTime < acceptanceRefreshDeadline &&
                (!acceptanceResult.HasValue || (acceptanceResult.Value && !cargoReady))) return false;
            bool succeeded = acceptanceResult ?? (dispatchedMissionCategory == FactionCategory.Active
                ? dispatchedAcceptance.status == TaskStatus.Completed
                : dispatchedAcceptance.status is TaskStatus.Assigned or TaskStatus.PrepReady or TaskStatus.Ready);
            bool inTabula = tradeTab == TradeTab.Tabula && quaestoriumOpen;
            bool factionDelivery = dispatchedMissionCategory == FactionCategory.Active &&
                tradeTab == TradeTab.FactionMissions;
            if (succeeded && inTabula)
                plannedMissionReceipt = (dispatchedAcceptance.Pointer, dispatchedMissionCategory == FactionCategory.Available);
            else if (succeeded)
                resetTradeScroll = true;
            dispatchedAcceptance = null;
            acceptanceResult = null;
            nextTradeRefresh = 0;
            if (factionDelivery)
            {
                // The native completion has returned. Batch selection reads the actual cargo slots,
                // independently of whether the optional Cargo UI view model has rebuilt yet.
                if (deliveryBatchMarket != null && succeeded)
                    QueueNextFactionDelivery();
                else EndFactionDeliveryBatch();
            }
        }
        return !TradeRefreshInProgress;
    }

    private void SettleTradeScroll()
    {
        if (resetTradeScroll)
        {
            Canvas.ForceUpdateCanvases();
            switch (tradeTab)
            {
                case TradeTab.Missions:
                    SettleMissionsScroll();
                    break;
                case TradeTab.Conciliator:
                    ScrollToTop(conciliatorScroll);
                    break;
                case TradeTab.FactionMissions:
                    ScrollToTop(localOfferScroll);
                    break;
                case TradeTab.Market:
                    ScrollToTop(marketProductScroll);
                    ScrollToTop(marketDetailScroll);
                    break;
                case TradeTab.Tabula:
                    ScrollToTop(tradeScroll);
                    break;
            }
            resetTradeScroll = false;
        }
        SetVisible(tradeRefreshBlocker, false);
    }

    private static void ScrollToTop(ScrollRect scroll)
    {
        scroll.StopMovement();
        // These lists are anchored at the top. Reset the position even while the list is empty or hidden.
        var position = scroll.content.anchoredPosition;
        position.y = 0;
        scroll.content.anchoredPosition = position;
        scroll.verticalNormalizedPosition = 1;
    }

    private void ClearTradeRefresh()
    {
        ForgetCircuit();
        visitPurchases.Clear();
        visitSales.Clear();
        circuitMarketHistory.Clear();
        provisions = default;
        ClearDirectSale();
        pendingDirectBuy = null;
        directBuy = null;
        pendingMissionAction = null;
        deliveryBatchMarket = null;
        skippedBatchDeliveries.Clear();
        pendingTradeOfferRefresh = null;
        dispatchedAcceptance = null;
        acceptanceResult = null;
        if (tradeRefreshBlocker != null) SetVisible(tradeRefreshBlocker, false);
    }
}
