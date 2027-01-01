using System;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using static VagrusQuaestor.TradeItinerary;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private readonly CursusLibrary routeLibrary = new(Path.Combine(Paths.BepInExRootPath, "quaestor", "cursus.json"));
    private string selectedListId = CursusLibrary.DefaultId;
    private int selectedListRevision;
    private bool libraryUnavailable;
    private TMP_Text selectedListLabel;
    private Button saveListButton;
    private Image saveListStatus;
    private RectTransform saveListTooltip, selectorOverlay, managerOverlay, routePrompt;
    private bool RouteLibraryModal => selectorOverlay != null || managerOverlay != null || routePrompt != null;

    private CursusLibrary.Entry SelectedList => libraryUnavailable ? null : routeLibrary.Find(selectedListId);
    private bool RouteDirty => SelectedList is not { } entry || !CursusLibrary.Matches(entry, route, routeLoop);

    /**
        <summary>Restores the route identity and revision saved with a campaign checkpoint.</summary>
    */
    private void RestoreListAssociation(RouteCheckpointStore.Checkpoint checkpoint)
    {
        selectedListId = null;
        selectedListRevision = 0;
        libraryUnavailable = false;
        try
        {
            var defaultList = routeLibrary.Find(CursusLibrary.DefaultId);
            if (checkpoint?.ListId != null)
            {
                selectedListId = routeLibrary.Find(checkpoint.ListId)?.Id;
                selectedListRevision = checkpoint.ListRevision ?? 0;
            }
            else if (checkpoint != null && checkpoint.Schema < RouteCheckpointStore.CurrentSchema)
            {
                defaultList = routeLibrary.ImportDefault(route, routeLoop);
                selectedListId = defaultList.Id;
                selectedListRevision = CursusLibrary.Matches(defaultList, route, routeLoop) ? defaultList.Revision : 0;
            }
            else if (checkpoint == null && CursusLibrary.Matches(defaultList, route, routeLoop))
            {
                selectedListId = defaultList.Id;
                selectedListRevision = defaultList.Revision;
            }
        }
        catch (Exception error)
        {
            libraryUnavailable = true;
            log.LogWarning($"QUAESTOR_ROUTE library unavailable: {error}");
        }
    }

    private void BuildRouteSelector(RectTransform content)
    {
        var selector = Button(content, "Select Cursus", OpenRouteSelector);
        Place(selector, 0, 1, 1, 1, 12, -86, -100, -52);
        selectedListLabel = Label(selector, "", 18, Paper);
        selectedListLabel.richText = false;
        Place(selectedListLabel.rectTransform, 0, 0, 1, 1, 12, 0, -35, 0);
        var arrow = Label(selector, "▼", 14, Paper, TextAnchor.MiddleCenter);
        Place(arrow.rectTransform, 1, 0, 1, 1, -30, 0, -4, 0);

        var save = Button(content, "Save Cursus", () => SaveRoute(null));
        Place(save, 1, 1, 1, 1, -94, -86, -55, -52);
        saveListButton = save.GetComponent<Button>();
        var disk = Surface(save, "Disk", Paper, false);
        Place(disk, .24f, .22f, .76f, .78f);
        Place(Surface(disk, "Disk label", Ink, false), .20f, .56f, .80f, .90f);
        Place(Surface(disk, "Disk shutter", Ink, false), .28f, .09f, .72f, .34f);
        var status = Surface(save, "Save status", Green, false);
        Place(status, 1, 0, 1, 0, -10, 2, -2, 10);
        saveListStatus = status.GetComponent<Image>();

        var gear = Button(content, "Manage saved Cursus lists", OpenRouteManager);
        Place(gear, 1, 1, 1, 1, -48, -86, -12, -52);
        DrawRouteGear(gear);
        saveListTooltip = Surface(content, "Save status tooltip", Ink, false);
        Place(saveListTooltip, 1, 1, 1, 1, -268, -113, -12, -89);
        var tooltip = Label(saveListTooltip, "", 15, Paper, TextAnchor.MiddleCenter);
        tooltip.richText = false;
        Place(tooltip.rectTransform, 0, 0, 1, 1);
        SetVisible(saveListTooltip, false);
        UpdateRouteSelector();
    }

    private static void DrawRouteGear(RectTransform parent)
    {
        var gear = Rect("Gear", parent);
        Place(gear, .5f, .5f, .5f, .5f, -11, -11, 11, 11);
        for (int i = 0; i < 4; i++)
        {
            var teeth = Surface(gear, "Gear teeth", Paper, false);
            Place(teeth, .36f, 0, .64f, 1);
            teeth.localEulerAngles = new Vector3(0, 0, i * 45);
        }
        Place(Surface(gear, "Gear center", Paper, false), .20f, .20f, .80f, .80f);
        Place(Surface(gear, "Gear hub", Ink, false), .38f, .38f, .62f, .62f);
    }

    private void UpdateRouteSelector()
    {
        if (selectedListLabel == null) return;
        try
        {
            var selected = SelectedList;
            bool dirty = RouteDirty;
            selectedListLabel.text = libraryUnavailable ? "Routes unavailable" : selected?.Name ?? "Recovered route";
            saveListButton.interactable = !libraryUnavailable && dirty;
            saveListStatus.color = dirty ? Red : Green;
            saveListTooltip.GetComponentInChildren<TMP_Text>().text = libraryUnavailable ? "Routes unavailable" :
                !dirty ? "Route saved" : selected == null ? "Save as new route" : $"Save changes to {selected.Name}";
        }
        catch (Exception error)
        {
            libraryUnavailable = true;
            selectedListLabel.text = "Routes unavailable";
            saveListButton.interactable = false;
            saveListStatus.color = Red;
            log.LogWarning($"QUAESTOR_ROUTE library unavailable: {error}");
        }
    }

    private void UpdateSaveTooltip()
    {
        if (saveListTooltip == null) return;
        bool show = cursusOpen && !quaestoriumOpen && !RouteLibraryModal && marketPicker == null &&
            RectTransformUtility.RectangleContainsScreenPoint(saveListButton.GetComponent<RectTransform>(), Input.mousePosition);
        if (show) saveListTooltip.SetAsLastSibling();
        SetVisible(saveListTooltip, show);
    }

    private void SaveRoute(Action after)
    {
        if (libraryUnavailable) return;
        var selected = SelectedList;
        if (selected == null)
        {
            OpenNamePrompt("Save as new", name =>
            {
                AdoptSavedList(routeLibrary.Create(name, route, routeLoop));
                after?.Invoke();
            });
            return;
        }
        void Write()
        {
            AdoptSavedList(routeLibrary.Save(selected.Id, route, routeLoop));
            after?.Invoke();
        }
        if (selectedListRevision != selected.Revision && RouteDirty)
            OpenRouteConfirmation("Overwrite saved route?", $"{selected.Name} has a newer saved version. Overwrite it?", Write, null);
        else TryRouteAction(Write);
    }

    private void AdoptSavedList(CursusLibrary.Entry entry)
    {
        selectedListId = entry.Id;
        selectedListRevision = entry.Revision;
        UpdateRouteSelector();
    }

    /**
        <summary>Handles the save, discard or cancel decision before switching named itineraries.</summary>
    */
    private void SelectRoute(CursusLibrary.Entry entry, bool fromManager = false)
    {
        CloseOverlay(ref selectorOverlay);
        if (entry.Id == selectedListId)
        {
            if (fromManager) CloseOverlay(ref managerOverlay);
            return;
        }
        void Switch()
        {
            ActivateRoute(entry);
            if (fromManager) CloseOverlay(ref managerOverlay);
        }
        if (RouteDirty)
            OpenRouteConfirmation("Save changes?", $"Save changes to {SelectedList?.Name ?? "this route"} before switching?",
                () => SaveRoute(Switch), Switch);
        else TryRouteAction(Switch);
    }

    /**
        <summary>Loads the saved definition and positions the comitatus marker relative to the caravan's location.</summary>
    */
    private void ActivateRoute(CursusLibrary.Entry entry)
    {
        var origin = caravan?.curNode;
        string currentSettlement = caravan != null && caravan.InSettlement() ? origin?.GetUID() : null;
        var next = CursusLibrary.PlaceMarker(entry, currentSettlement, uid =>
        {
            if (origin == null) return null;
            if (origin.GetUID() == uid) return 0;
            var node = Node.FindByUID(uid);
            if (node == null) return null;
            try
            {
                int distance = origin.GetDistanceDynamic(node);
                return distance > 0 && distance < int.MaxValue ? distance : null;
            }
            catch (Exception error) { ReportInterfaceReadError("choosing nearest route stop", error); return null; }
        });
        route.Clear();
        route.AddRange(next);
        routeLoop = entry.Loop;
        AdoptSavedList(entry);
        RouteEdited();
        ForgetCircuit();
        circuitMarketHistory.Clear();
        ClearMarketBrowse();
        missionLegCosts.Clear();
        displayedTradeRows = null;
        resetTradeScroll = true;
        ApplyLoopAppearance();
        BuildRouteRows();
        RefreshCurrentMarket(force: true);
        ScrollToTop(routeScroll);
    }

    private RectTransform RouteOverlay(string name, bool dismissOutside, Action close)
    {
        CancelRouteDrag();
        ClosePicker();
        var overlay = Rect(name, root);
        if (dismissOutside)
        {
            var backdrop = Button(overlay, "Dismiss route selector", close);
            backdrop.GetComponent<Button>().transition = Selectable.Transition.None;
            backdrop.GetComponent<Image>().color = Color.clear;
            Place(backdrop, 0, 0, 1, 1);
        }
        else Place(Surface(overlay, "Modal input cover", new Color(0, 0, 0, .26f)), 0, 0, 1, 1);
        Place(overlay, 0, 0, 1, 1);
        overlay.SetAsLastSibling();
        return overlay;
    }

    private void OpenRouteSelector()
    {
        CloseOverlay(ref selectorOverlay);
        if (libraryUnavailable) { ShowRouteError("The route library could not be read."); return; }
        TryRouteAction(() =>
        {
            var entries = routeLibrary.Entries.OrderBy(entry => entry.Id != CursusLibrary.DefaultId)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            selectorOverlay = RouteOverlay("Cursus selector", true, () => CloseOverlay(ref selectorOverlay));
            var box = Surface(selectorOverlay, "Route options", Panel);
            Place(box, .60f, .45f, .985f, .95f, 22, 0, -120, -114);
            var list = Scroll(box, 4, 4, (entries.Length + 1) * 37, out _);
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                var button = Button(list, entry.Name, () => SelectRoute(entry));
                Place(button, 0, 1, 1, 1, 0, -(i + 1) * 37 + 3, 0, -i * 37);
                var label = Label(button, entry.Name, 18, Paper);
                label.richText = false;
                Place(label.rectTransform, 0, 0, 1, 1, 10, 0, -8, 0);
            }
            var create = Button(list, "Save as new", () =>
            {
                CloseOverlay(ref selectorOverlay);
                OpenNamePrompt("Save as new", name => AdoptSavedList(routeLibrary.Create(name, route, routeLoop)));
            });
            Place(create, 0, 1, 1, 1, 0, -(entries.Length + 1) * 37 + 3, 0, -entries.Length * 37);
            FillLabel(create, "Save as new…");
        });
    }

    private void OpenRouteManager()
    {
        CloseOverlay(ref managerOverlay);
        CloseOverlay(ref selectorOverlay);
        if (libraryUnavailable) { ShowRouteError("The route library could not be read."); return; }
        TryRouteAction(() =>
        {
            var entries = routeLibrary.Entries.OrderBy(entry => entry.Id != CursusLibrary.DefaultId)
                .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            managerOverlay = RouteOverlay("Manage Cursus lists", false, null);
            var box = Rect("Route manager", managerOverlay);
            Place(box, .27f, .15f, .73f, .85f);
            var paper = Parchment(box);
            Header(paper, "Manage Cursus", () => CloseOverlay(ref managerOverlay));
            var list = Scroll(paper, 56, 12, entries.Length * 44, out _);
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                var row = Surface(list, "Saved route", new Color(.49f, .33f, .16f, .13f));
                Place(row, 0, 1, 1, 1, 0, -(i + 1) * 44 + 3, 0, -i * 44);
                var select = Button(row, "Select route", () => SelectRoute(entry, fromManager: true));
                if (entry.Id == selectedListId)
                {
                    var button = select.GetComponent<Button>();
                    var colors = button.colors;
                    colors.normalColor = colors.selectedColor = new Color(.56f, .38f, .14f);
                    button.colors = colors;
                }
                var label = Label(select, entry.Name, 18, Paper);
                label.richText = false;
                Place(label.rectTransform, 0, 0, 1, 1, 8, 0, -8, 0);
                var copy = Button(row, "Copy route", () => OpenNamePrompt("Copy route", name =>
                {
                    routeLibrary.Copy(entry.Id, name);
                    OpenRouteManager();
                }));
                float copyWidth = FitActionButton(copy, "Copy", 18, 32, 39);
                Place(select, 0, .5f, 1, .5f, 4, -16, -43 - copyWidth, 16);
                var delete = RouteControl(row, "Delete route", -35, entry.Id == CursusLibrary.DefaultId ? null : () =>
                {
                    bool activeList = entry.Id == selectedListId;
                    string detail = activeList ? " Default will load." + (RouteDirty ? " Unsaved changes will be lost." : "") : "";
                    OpenRouteConfirmation("Delete route?", $"Delete {entry.Name}?{detail}", () =>
                    {
                        routeLibrary.Delete(entry.Id);
                        if (activeList) ActivateRoute(routeLibrary.Find(CursusLibrary.DefaultId));
                        OpenRouteManager();
                    }, null);
                });
                DrawTrash(delete.GetComponent<RectTransform>());
            }
        });
    }

    private RectTransform OpenRoutePrompt(string title, float halfHeight = 108)
    {
        CloseOverlay(ref routePrompt);
        routePrompt = RouteOverlay("Cursus dialog", false, null);
        var box = Rect("Dialog", routePrompt);
        Place(box, .5f, .5f, .5f, .5f, -250, -halfHeight, 250, halfHeight);
        var paper = Parchment(box);
        Header(paper, title, () => CloseOverlay(ref routePrompt));
        return paper;
    }

    private void OpenNamePrompt(string title, Action<string> accept)
    {
        var paper = OpenRoutePrompt(title);
        var holder = Surface(paper, "Name field", Paper);
        Place(holder, 0, 1, 1, 1, 18, -101, -18, -57);
        DrawOutline(holder, Muted, 1);
        var viewport = Rect("Text area", holder);
        Place(viewport, 0, 0, 1, 1, 8, 4, -8, -4);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = Label(viewport, "", 20, Ink);
        text.richText = false;
        Place(text.rectTransform, 0, 0, 1, 1);
        var hint = Label(viewport, "Route name", 20, Muted);
        Place(hint.rectTransform, 0, 0, 1, 1);
        var field = holder.gameObject.AddComponent<TMP_InputField>();
        field.textViewport = viewport;
        field.textComponent = text;
        field.placeholder = hint;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.richText = false;
        field.onValueChanged.AddListener((UnityAction<string>)(value =>
        {
            var elements = new StringInfo(value);
            if (elements.LengthInTextElements > CursusLibrary.NameLimit)
                field.SetTextWithoutNotify(elements.SubstringByTextElements(0, CursusLibrary.NameLimit));
        }));
        var error = Label(paper, "", 16, Red);
        error.richText = false;
        Place(error.rectTransform, 0, 1, 1, 1, 18, -140, -18, -106);
        var confirm = Button(paper, "Save named route", () =>
        {
            string name = field.text;
            try
            {
                var previous = routePrompt;
                accept(name);
                if (routePrompt == previous) CloseOverlay(ref routePrompt);
            }
            catch (Exception failure) { error.text = failure.Message; }
        });
        Place(confirm, .5f, 0, .5f, 0, -80, 14, 80, 50);
        FillLabel(confirm, "Save");
        field.Select();
        field.ActivateInputField();
    }

    private void OpenRouteConfirmation(string title, string message, Action yes, Action no, bool richText = false)
    {
        var paper = OpenRoutePrompt(title, richText ? 138 : 108);
        var text = Label(paper, message, 18, Ink, TextAnchor.MiddleCenter);
        text.richText = richText;
        text.enableWordWrapping = true;
        if (richText)
        {
            text.enableAutoSizing = true;
            text.fontSizeMin = 14;
            text.fontSizeMax = 18;
            text.overflowMode = TextOverflowModes.Overflow;
        }
        Place(text.rectTransform, 0, 0, 1, 1, 18, 60, -18, -54);
        var confirm = Button(paper, "Yes", () => { CloseOverlay(ref routePrompt); TryRouteAction(yes); });
        Place(confirm, .5f, 0, .5f, 0, -152, 15, -8, 52);
        FillLabel(confirm, "Yes");
        var discard = Button(paper, "No", () => { CloseOverlay(ref routePrompt); if (no != null) TryRouteAction(no); });
        Place(discard, .5f, 0, .5f, 0, 8, 15, 152, 52);
        FillLabel(discard, "No");
    }

    private void TryRouteAction(Action action)
    {
        try { action(); }
        catch (Exception error)
        {
            log.LogWarning($"QUAESTOR_ROUTE list operation failed: {error}");
            ShowRouteError(error.Message);
        }
    }

    private void ShowRouteError(string message)
    {
        var paper = OpenRoutePrompt("Unable to save route");
        var label = Label(paper, message, 18, Red, TextAnchor.MiddleCenter);
        label.richText = false;
        label.enableWordWrapping = true;
        Place(label.rectTransform, 0, 0, 1, 1, 18, 18, -18, -55);
    }

    private static void CloseOverlay(ref RectTransform overlay)
    {
        if (overlay == null) return;
        // The EventSystem may dismiss a popup before a native Update observes the same mouse release.
        if (active != null)
        {
            active.pointerFrame = Time.frameCount;
            active.blockMapPointer = true;
            active.pointerCaptured = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
        }
        overlay.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(overlay.gameObject);
        overlay = null;
    }

    private void CloseRouteDialogs()
    {
        CloseOverlay(ref routePrompt);
        CloseOverlay(ref selectorOverlay);
        CloseOverlay(ref managerOverlay);
    }
}
