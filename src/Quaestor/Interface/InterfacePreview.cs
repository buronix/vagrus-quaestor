using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static VagrusQuaestor.TradeItinerary;

namespace VagrusQuaestor;

/**
    <summary>Owns the Cursus editor and Quaestorium overlay independently of trade tracing.</summary>
*/
/**
    <summary>Owns the campaign interface and coordinates native game interactions with managed itinerary and trade data.</summary>
*/
internal sealed partial class InterfacePreview
{
    private static readonly Color Ink = new(.19f, .14f, .10f);
    private static readonly Color Panel = new(.90f, .85f, .76f);
    private static readonly Color Paper = new(.96f, .91f, .81f);
    private static readonly Color Muted = new(.44f, .35f, .25f);
    private static readonly Color Blue = new(.13f, .32f, .52f);
    private static readonly Color Amber = new(.51f, .28f, .07f);
    private static readonly Color Teal = new(.10f, .36f, .32f);
    private static readonly Color Green = new(.20f, .37f, .12f);
    private static readonly Color Red = new(.62f, .19f, .13f);
    private static readonly Color CurrentStopTint = new(.86f, .61f, .22f, .30f);
    private static readonly Color RepeatedStopTint = new(.54f, .54f, .54f, .34f);

    private static InterfacePreview active;
    private readonly ManualLogSource log;
    private readonly bool traceTabulaSnapshot;
    private readonly bool traceTabulaTiming;
    private bool routeLoop;
    private readonly TradeItinerary route;
    private readonly List<(TMP_Text Name, RectTransform Badge, Image Flag, Button Up, Button Down, Button Trash,
        Image Highlight, RectTransform DragOutline, TMP_Text LegEstimate, RectTransform Footprint)> routeRows = new();
    private readonly Dictionary<string, string> settlementNames = new();
    private RectTransform root;
    private RectTransform cursus, quaestorium, launchers;
    private Canvas canvas;
    private TMP_FontAsset font;
    private Texture2D cursusArt, quaestoriumArt, reverseArt;
    private Sprite priceBorder, parchment, travelIcon;
    private Texture2D stackIconTexture;
    private float nextHudUpdate;
    private bool cursusOpen, quaestoriumOpen, failed;
    private bool builtLogged;
    private Caravan caravan;

    private InterfacePreview(ManualLogSource log, bool traceTabulaSnapshot, bool traceMissionsSnapshot, bool traceTabulaTiming)
    {
        this.log = log;
        this.traceTabulaSnapshot = traceTabulaSnapshot;
        this.traceTabulaTiming = traceTabulaTiming;
        this.traceMissionsSnapshot = traceMissionsSnapshot;
        route = new TradeItinerary(ComitatusMarker);
    }

    /**
        <summary>Creates the campaign overlay controller and installs its native update and input hooks.</summary>
    */
    public static void Install(Harmony harmony, ManualLogSource log, bool traceTabulaSnapshot, bool traceMissionsSnapshot,
        bool traceTabulaTiming)
    {
        try
        {
            var lateUpdate = AccessTools.DeclaredMethod(typeof(Caravan), "LateUpdate", Type.EmptyTypes)
                ?? throw new MissingMethodException(nameof(Caravan), "LateUpdate");
            active = new InterfacePreview(log, traceTabulaSnapshot, traceMissionsSnapshot, traceTabulaTiming);
            harmony.Patch(lateUpdate, postfix: new HarmonyMethod(typeof(InterfacePreview), nameof(AfterCaravanUpdate)));
            log.LogInfo("QUAESTOR_INTERFACE preview hook installed");
            active.InstallTooltipGuard(harmony);
            active.InstallInputGuards(harmony);
            active.InstallCheckpointHooks(harmony);
            active.InstallRouteProgress(harmony);
            active.InstallAcceptanceObserver(harmony);
            active.InstallDirectTrade(harmony);
        }
        catch (Exception error) { log.LogWarning($"QUAESTOR_INTERFACE install failed: {error}"); }
    }

    private static void AfterCaravanUpdate(Caravan __instance)
    {
        if (active == null || active.failed) return;
        try { active.Update(__instance); }
        catch (Exception error)
        {
            active.failed = true;
            if (active.root != null) active.root.gameObject.SetActive(false);
            active.log.LogWarning($"QUAESTOR_INTERFACE preview stopped: {error}");
        }
    }

    /**
        <summary>Updates the active campaign overlay, respecting native modal ownership and the game-thread lifecycle.</summary>
    */
    private void Update(Caravan current)
    {
        caravan = current;
        PollRouteSaves();
        bool campaign = current.curNode != null && !current.IsOpenMainMenuUI() && !current.IsOpenVagrusCreationUI();
        if (!campaign)
        {
            CloseRouteDialogs();
            pendingMarketReview = null;
            pendingJournalSelection = null;
            pendingFactionJournal = null;
            displayedConciliatorFactions = null;
            if (conciliatorStatus != null) conciliatorStatus.text = "";
            ClearMissionsReturn();
            ClearTradeRefresh();
            ClearMarketBrowse();
            CloseLocalOffers();
            CancelRouteDrag();
            if (iconHandles.Count > 0)
            {
                ReleaseCampaignIcons();
                displayedTradeRows = null;
            }
            if (root != null) SetVisible(root, false);
            return;
        }
        if (browsedMarket != null && browsedMarket != CurrentActionMarket()) ClearMarketBrowse();
        UpdateTradeVisit();
        UpdateDirectSale();
        UpdateDirectBuy();
        if (NativeModalIsOpen(current))
        {
            CloseRouteDialogs();
            CloseMarketDestinationPicker();
            ObserveRouteProgress();
            if (pendingMissionAction.HasValue && deliveryBatchMarket != null)
                EndFactionDeliveryBatch();
            pendingMissionAction = null;
            CancelRouteDrag();
            if (root != null)
            {
                SetVisible(cursus, false);
                SetVisible(quaestorium, false);
                var group = launchers.GetComponent<CanvasGroup>();
                group.interactable = false;
                group.blocksRaycasts = false;
            }
            return;
        }
        ApplyLoadedRoute();
        ObserveRouteProgress();
        FinishJournalSelection();
        FinishFactionJournalSelection();
        if (root == null) Build();
        PollTradeOfferRefresh();
        FinishMarketReview();
        SetVisible(root, true);
        var launcherGroup = launchers.GetComponent<CanvasGroup>();
        if (!launcherGroup.interactable)
        {
            launcherGroup.interactable = true;
            launcherGroup.blocksRaycasts = true;
        }
        if (Time.unscaledTime >= nextHudUpdate)
        {
            nextHudUpdate = Time.unscaledTime + .2f;
            UpdateHudBounds(current);
            if (cursusOpen) RefreshCurrentMarket();
        }
        SetVisible(cursus, cursusOpen);
        SetVisible(quaestorium, quaestoriumOpen);
        UpdateSaveTooltip();
        UpdateMissionDeadlineTooltip();
        UpdateConciliatorTooltip();
        HandleEscape();
        if (quaestoriumOpen)
        {
            TryOpenDirectSale();
            TryOpenDirectBuy();
            FinishPendingMissionAction();
            RefreshLocalOfferBoard();
            if (FinishTradeRefresh())
            {
                RefreshTradePlan();
                SettleTradeScroll();
            }
            UpdateCampaignIcons();
            if (tradeTab == TradeTab.Tabula && tabulaCalculationIndicator.gameObject.activeInHierarchy)
                tabulaCalculationIndicator.localRotation = Quaternion.Euler(0, 0, -180 * Time.unscaledTime);
        }
        else PauseCircuitSearch();
        UpdateRouteDrag();
    }

    private static bool NativeModalIsOpen(Caravan current) =>
        current.IsOpenCampUI() || current.IsOpenCrewCombatUI() || current.IsOpenHeroSelectUI() ||
        current.IsOpenMarketQtyUI() || current.IsOpenMessageBoxUI() || Caravan.game?.eventUIIsON == true;

    /**
        <summary>Creates the shared campaign canvas and the Cursus and Quaestorium launchers.</summary>
    */
    private void Build()
    {
        routeRows.Clear();
        displayedTradeRows = null;
        font = TMP_Settings.defaultFontAsset;
        cursusArt ??= LoadArt("cursus-route");
        quaestoriumArt ??= LoadArt("cursus-concepts");
        reverseArt ??= LoadArt("reverse-route");
        parchment = Resources.Load<Sprite>("baseui/settlement-base");
        priceBorder = Resources.Load<Sprite>("market/offers-border");
        stackIconTexture ??= CreateStackIconTexture();
        travelIcon = Resources.Load<Sprite>("nodes/buttons/travel");
        root = Rect("Quaestor Preview");
        canvas = root.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1200;
        var scaler = root.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 900);
        scaler.matchWidthOrHeight = 0.5f;
        root.gameObject.AddComponent<GraphicRaycaster>();

        BuildCursus();
        BuildQuaestorium();
        launchers = Rect("Quaestor toggles", root);
        launchers.gameObject.AddComponent<CanvasGroup>();
        Launcher("Quaestorium", quaestoriumArt, new UnityEngine.Rect(90f / 2172, 76f / 724, 570f / 2172, 570f / 724), 0, ToggleQuaestorium);
        Launcher("Cursus", cursusArt, new UnityEngine.Rect(0, 0, 1, 1), 50, ToggleCursus);
        UpdateHudBounds(caravan);
        if (!builtLogged)
        {
            builtLogged = true;
            log.LogInfo($"QUAESTOR_INTERFACE preview canvas ready routeRows={route.Count} parchment={parchment != null} font={font?.name} nativeBorder={priceBorder != null} stackIcon={stackIconTexture != null}");
        }
    }

    private void Launcher(string name, Texture texture, UnityEngine.Rect uv, int left, Action action)
    {
        var button = Button(launchers, name, action);
        Place(button, 0, 0, 0, 0, left, 0, left + 46, 46);
        Picture(button, texture, uv, 2, 2, 44, 44);
    }

    private void UpdateHudBounds(Caravan current)
    {
        var logCanvas = current.gameLogUI?.canvas;
        if (logCanvas != null)
        {
            canvas.sortingLayerID = logCanvas.sortingLayerID;
            canvas.sortingOrder = Math.Min(32767, Math.Max(1200, logCanvas.sortingOrder + 2));
        }
        // Keep the launchers to the left of the calendar and chart art even when the holder includes blank space.
        float right = -root.rect.width * .23f;
        var calendar = current.calendarUI;
        var marker = calendar?.imgBase?.rectTransform;
        var calendarCanvas = calendar?.canvas;
        if (marker != null && calendarCanvas != null && marker.gameObject.activeInHierarchy)
        {
            var camera = calendarCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : calendarCanvas.worldCamera;
            var pixel = RectTransformUtility.WorldToScreenPoint(camera, marker.TransformPoint(new Vector3(marker.rect.xMin, marker.rect.yMax)));
            if (pixel.x > Screen.width * .55f && RectTransformUtility.ScreenPointToLocalPointInRectangle(root, pixel, null, out var local))
                right = Math.Min(right, local.x - root.rect.xMax - 18);
        }
        Place(launchers, 1, 1, 1, 1, right - 96, -62, right, -16);
    }

    private void ToggleCursus()
    {
        cursusOpen = !cursusOpen;
        CancelRouteDrag();
        ClosePicker();
        CloseRouteDialogs();
        if (!cursusOpen) return;
        RefreshCurrentMarket();
        UpdateRouteRows();
        ScrollToTop(routeScroll);
    }

    private void ToggleQuaestorium()
    {
        if (TradeRefreshInProgress) return;
        if (RouteLibraryModal) return;
        quaestoriumOpen = !quaestoriumOpen;
        CloseMarketDestinationPicker();
        pendingMissionAction = null;
        CancelRouteDrag();
        CloseLocalOffers();
        if (quaestoriumOpen)
        {
            restoreMissionsScroll = CanReturnToMissions(caravan.curNode?.GetUID(), caravan.InSettlement());
            SetTradeTab(restoreMissionsScroll ? TradeTab.Missions : TradeTab.Tabula);
            nextTradeRefresh = 0;
            resetTradeScroll = true;
        }
    }

    private void BuildCursus()
    {
        cursus = Rect("Cursus", root);
        Place(cursus, .60f, .05f, .985f, .95f);
        var content = Parchment(cursus);
        Header(content, "Cursus", () => { cursusOpen = false; CancelRouteDrag(); ClosePicker(); CloseRouteDialogs(); });
        BuildRouteSelector(content);
        AddInsertionButton(content, "Next", Insertion.Next, 0);
        AddInsertionButton(content, "Start", Insertion.Start, .185f);
        AddInsertionButton(content, "End", Insertion.End, .37f);
        var reverse = Button(content, "Reverse route", () =>
        {
            ClosePicker();
            CancelRouteDrag();
            route.Reverse();
            RouteEdited();
            UpdateRouteRows();
        });
        Place(reverse, .555f, 1, .555f, 1, 0, -122, 34, -92);
        Picture(reverse, reverseArt, new UnityEngine.Rect(.54f, .08f, .42f, .84f), 4, 3, 30, 27);
        BuildLoopButton(content);
        routeContent = Scroll(content, 130, 0, route.Count * RouteRowHeight, out routeScroll);
        BuildRouteRows();
    }

    private void BuildRouteRows()
    {
        CancelRouteDrag();
        for (int i = routeContent.childCount - 1; i >= 0; i--)
        {
            var child = routeContent.GetChild(i).gameObject;
            child.SetActive(false);
            UnityEngine.Object.Destroy(child);
        }
        routeRows.Clear();
        routeContent.sizeDelta = new Vector2(0, route.Count * RouteRowHeight);
        for (int i = 0; i < route.Count; i++)
        {
            int index = i;
            var row = OutlinedRow(routeContent, "Route row");
            Place(row, 0, 1, 1, 1, 0, -(i + 1) * RouteRowHeight + 3, 0, -i * RouteRowHeight);
            var glow = Surface(row, "Route row status", Color.clear, false);
            Place(glow, 0, 0, 1, 1, 1, 1, -1, -1);
            AddRouteDrag(row, index);
            var badge = Rect("Market marker", row);
            Place(badge, 0, .5f, 0, .5f, 16, -5, 26, 5);
            badge.localEulerAngles = new Vector3(0, 0, 45);
            DrawOutline(badge, Amber, 1.5f);
            var flag = Glyph(row, 6, 7, 38, 43);
            var name = Label(row, "", 18, Ink);
            name.enableAutoSizing = true;
            name.fontSizeMin = 11;
            name.fontSizeMax = 18;
            Place(name.rectTransform, 0, 0, 1, 1, 42, 0, -210, 0);
            var legEstimate = Label(row, "", 13, Muted);
            legEstimate.alignment = TextAlignmentOptions.MidlineRight;
            legEstimate.enableAutoSizing = true;
            legEstimate.fontSizeMin = 10;
            legEstimate.fontSizeMax = 13;
            Place(legEstimate.rectTransform, 1, .5f, 1, .5f, -207, -19, -139, 19);
            var footprint = AddFootprint(row);
            var up = RouteControl(row, "Move up", -116, () => Move(index, -1));
            DrawArrow(up.GetComponent<RectTransform>(), true);
            var down = RouteControl(row, "Move down", -79, () => Move(index, 1));
            DrawArrow(down.GetComponent<RectTransform>(), false);
            var trash = RouteControl(row, "Remove stop", -42, () => RemoveStop(index));
            DrawTrash(trash.GetComponent<RectTransform>());
            var outline = Rect("Dragged stop highlight", row);
            Place(outline, 0, 0, 1, 1);
            DrawOutline(outline, new Color(.83f, .55f, .17f), 2);
            SetVisible(outline, false);
            routeRows.Add((name, badge, flag, up, down, trash, glow.GetComponent<Image>(), outline, legEstimate, footprint));
        }
        dragLine = Surface(routeContent, "Drop position", Blue, false);
        SetVisible(dragLine, false);
        UpdateRouteRows();
    }

    private Button RouteControl(RectTransform row, string name, int left, Action action)
    {
        var control = Button(row, name, action);
        Place(control, 1, .5f, 1, .5f, left, -16, left + 31, 16);
        return control.GetComponent<Button>();
    }

    private void Move(int index, int delta)
    {
        int next = index + delta;
        if ((uint)next < (uint)route.Count) MoveStop(index, next);
    }

    private void MoveStop(int index, int destination)
    {
        CancelRouteDrag();
        route.Move(index, destination);
        RouteEdited();
        UpdateRouteRows();
    }

    private void RemoveStop(int index)
    {
        if (route[index] == ComitatusMarker) return;
        route.RemoveAt(index);
        RouteEdited();
        BuildRouteRows();
    }

    private void UpdateRouteRows()
    {
        var marker = caravan?.caravanFlagRenderer?.sprite;
        var stops = route.EffectiveStopIndices(routeLoop);
        var effectiveStops = new HashSet<int>(stops);
        int next = route.NextStopIndex(routeLoop);
        bool atNext = next >= 0 && route[next] == currentMarketUid;
        string position = currentMarketUid != null && !atNext ? $"Comitatus ({SettlementName(currentMarketUid)})" : "Comitatus";
        if (next < 0 && stops.Count > 0) position += " · Route complete";
        var distances = ReadLegDistances(stops, next);
        for (int i = 0; i < route.Count; i++)
        {
            var row = routeRows[i];
            bool comitatus = route[i] == ComitatusMarker;
            bool currentNext = i == next && atNext;
            bool repeated = !comitatus && !effectiveStops.Contains(i);
            row.Name.text = comitatus ? position : SettlementName(route[i]);
            row.Name.color = repeated ? Red : comitatus || currentNext ? Blue : Ink;
            row.Highlight.enabled = repeated || currentNext;
            row.Highlight.color = repeated ? RepeatedStopTint : CurrentStopTint;
            row.Flag.sprite = comitatus || currentNext ? marker : null;
            row.Flag.enabled = row.Flag.sprite != null;
            SetVisible(row.Badge, !row.Flag.enabled);
            row.Up.interactable = i > 0;
            row.Down.interactable = i + 1 < route.Count;
            row.Trash.gameObject.SetActive(!comitatus);
            bool hasDistance = distances.TryGetValue(i, out var cost);
            row.LegEstimate.text = hasDistance ? FormatLegEstimate(cost, i == next) : "";
            if (row.Footprint != null) SetVisible(row.Footprint, hasDistance);
        }
    }

    private void BuildQuaestorium()
    {
        var backdrop = Surface(root, "Quaestorium overlay", new Color(.07f, .06f, .05f, .72f));
        Place(backdrop, 0, 0, 1, 1);
        quaestorium = backdrop;
        var frame = Rect("Quaestorium", backdrop);
        Place(frame, .035f, .055f, .965f, .92f);
        var window = Parchment(frame);
        Header(window, "Quaestorium", ToggleQuaestorium);
        BuildTradeTabs(window);
        tabulaPage = Rect("Tabula", window);
        Place(tabulaPage, 0, 0, 1, 1, 0, 0, 0, -91);
        tradeStatus = Label(tabulaPage, "", 16, Blue);
        Place(tradeStatus.rectTransform, 0, 1, 1, 1, 16, -30, -16, 0);

        string[] columns = { "Goods", "Action", "Cash flow", "Total cash", "Market", "Cargo", "Free\nslots" };
        var heads = OutlinedRow(tabulaPage, "Column headers");
        Place(heads, 0, 1, 1, 1, 16, -67, -29, -33);
        for (int i = 0; i < columns.Length; i++)
            Cell(heads, i, columns[i], Muted, 15, inset: 6).alignment = TextAlignmentOptions.Midline;
        tradeRows = Scroll(tabulaPage, 72, 16, 0, out tradeScroll);
        BuildTabulaCalculation();
        BuildLocalOffers(window);
        BuildMarketPage(window);
        BuildMissionsPage(window);
        BuildConciliatorPage(window);
        SetTradeTab(TradeTab.Tabula);
        BuildTradeRefreshBlocker();
    }

    private static readonly float[] Columns = { 0, .155f, .339f, .522f, .636f, .777f, .948f, 1 };

    private void FreeSlotsCell(RectTransform row, int? slots) =>
        Cell(row, 6, slots?.ToString(CultureInfo.InvariantCulture) ?? "—", Ink, 14, inset: 6)
            .alignment = TextAlignmentOptions.Midline;

    private TMP_Text Cell(RectTransform row, int column, string value, Color color, int size = 16, int inset = 10,
        bool topHalf = false, bool bottomHalf = false)
    {
        var text = Label(row, value, size, color);
        text.enableAutoSizing = true;
        text.fontSizeMin = 11;
        text.fontSizeMax = size;
        Place(text.rectTransform, Columns[column], topHalf ? .5f : 0, Columns[column + 1], bottomHalf ? .5f : 1,
            inset, topHalf ? 0 : 3, -6, bottomHalf ? 0 : -3);
        return text;
    }

    private static string Cargo(int units, int stack) => $"{units} ({StackCount(units, stack)}";
    private static string StackCount(int units, int stack) => ((double)units / stack).ToString("0.##", CultureInfo.InvariantCulture);

    private void PriceCell(RectTransform row, TradePlanner.TradeRow sale)
    {
        var frame = Surface(row, "Price frame", new Color(.53f, .37f, .18f, .65f), false);
        Place(frame, Columns[2], 0, Columns[3], 1, 5, 3, -6, -3);
        var border = frame.GetComponent<Image>();
        if (priceBorder != null)
        {
            border.sprite = priceBorder;
            border.color = Color.white;
        }
        else
            Place(Surface(frame, "Price inset", Panel, false), 0, 0, 1, 1, 1, 1, -1, -1);
        var text = Rect("Coins", frame).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font;
        text.fontSize = 15;
        text.enableAutoSizing = true;
        text.fontSizeMin = 10;
        text.fontSizeMax = 15;
        text.color = Green;
        text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        string detail = sale.TurnIn is { } delivery
            ? delivery.Projected ? "Reward if accepted" : "Contract reward" :
            $"{caravan.FormatMoney(sale.PerUnit, true, true, 3)} / unit";
        text.text = $"Est. +{caravan.FormatMoney(sale.Total, true, true, 3)}\n{detail}";
        Place(text.rectTransform, 0, 0, 1, 1, 8, 1, -4, -1);
    }

}
