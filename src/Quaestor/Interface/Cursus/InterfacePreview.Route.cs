using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;
using static VagrusQuaestor.TradeItinerary;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private enum Insertion { Next, Start, End }
    private RectTransform marketPicker;
    private string currentMarketUid;
    private string routeOriginUid;
    private (int Day, int Remaining, int Daily) routeMovement;
    private Button loopButton;

    private string SettlementName(string uid)
    {
        if (settlementNames.TryGetValue(uid, out var name)) return name;
        name = Node.FindByUID(uid)?.GetName(false, false);
        if (string.IsNullOrWhiteSpace(name)) return uid;
        settlementNames.Add(uid, name);
        return name;
    }

    /**
        <summary>Updates route row labels and leg estimates for the current caravan position.</summary>
    */
    private void RefreshCurrentMarket(bool force = false)
    {
        string origin = caravan.curNode?.GetUID();
        string uid = caravan.InSettlement() ? origin : null;
        var movement = (Calendar.Instance?.DayStamp ?? -1, caravan.GetMove(), caravan.GetMaxMove());
        if (!force && uid == currentMarketUid && routeOriginUid == origin && routeMovement == movement) return;
        currentMarketUid = uid;
        routeOriginUid = origin;
        routeMovement = movement;
        UpdateRouteRows();
    }

    private string FormatLegEstimate(int? steps, bool next)
    {
        if (steps is not int cost) return "—";
        // The next leg uses today's remaining movement. Other rows estimate each leg independently.
        int? days = cost == 0 ? 0 : TradePlanner.EstimateTravelDays(cost, next ? routeMovement.Remaining : 0,
            routeMovement.Daily);
        string stepsLabel = cost == 1 ? "1 step" : $"{cost} steps";
        return days is int estimate ? $"{stepsLabel}\n~{estimate}d" : stepsLabel;
    }

    private void AddInsertionButton(RectTransform parent, string label, Insertion insertion, float left)
    {
        var button = Button(parent, "Add at " + label, () => OpenMarketPicker(insertion));
        Place(button, left, 1, left + .185f, 1, 0, -122, -5, -92);
        var icon = Rect("Insertion symbol", button);
        Place(icon, 0, .5f, 0, .5f, 5, -12, 29, 12);
        float plusY = insertion == Insertion.Start ? .75f : insertion == Insertion.End ? .25f : .45f;
        float plusX = insertion == Insertion.Next ? .72f : .5f;
        Place(Surface(icon, "Plus horizontal", Paper, false), plusX - .18f, plusY - .045f, plusX + .18f, plusY + .045f);
        Place(Surface(icon, "Plus vertical", Paper, false), plusX - .045f, plusY - .18f, plusX + .045f, plusY + .18f);
        if (insertion == Insertion.Next)
        {
            Place(Surface(icon, "Current-stop mark", Paper, false), .14f, .64f, .32f, .87f);
            Place(Surface(icon, "Next-stop line", Paper, false), .18f, .25f, .38f, .32f);
        }
        else
        {
            float lineY = insertion == Insertion.Start ? .19f : .63f;
            Place(Surface(icon, "First line", Paper, false), .22f, lineY, .78f, lineY + .065f);
            Place(Surface(icon, "Second line", Paper, false), .22f, lineY + .13f, .78f, lineY + .195f);
        }
        var text = Label(button, label, 16, Paper);
        text.enableAutoSizing = true;
        text.fontSizeMin = 12;
        text.fontSizeMax = 16;
        Place(text.rectTransform, 0, 0, 1, 1, 31, 0, -4, 0);
    }

    private void BuildLoopButton(RectTransform parent)
    {
        var button = Button(parent, "Loop route", () =>
        {
            routeLoop = !routeLoop;
            RouteEdited();
            ApplyLoopAppearance();
            UpdateRouteRows();
        });
        Place(button, .555f, 1, .86f, 1, 42, -122, 0, -92);
        loopButton = button.GetComponent<Button>();
        var symbol = Rect("Infinity", button).gameObject.AddComponent<Text>();
        symbol.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        symbol.text = "∞";
        symbol.fontSize = 21;
        symbol.alignment = TextAnchor.MiddleCenter;
        symbol.color = Paper;
        symbol.raycastTarget = false;
        Place(symbol.rectTransform, 0, 0, 0, 1, 4, 0, 27, 0);
        var label = Label(button, "Loop", 16, Paper);
        Place(label.rectTransform, 0, 0, 1, 1, 29, 0, -4, 0);
        ApplyLoopAppearance();
    }

    private void ApplyLoopAppearance()
    {
        var colors = loopButton.colors;
        colors.normalColor = routeLoop ? new Color(.56f, .38f, .14f) : new Color(.30f, .24f, .17f);
        colors.highlightedColor = routeLoop ? new Color(.68f, .49f, .22f) : new Color(.45f, .34f, .21f);
        colors.selectedColor = colors.normalColor;
        loopButton.colors = colors;
    }

    private RectTransform AddFootprint(RectTransform row)
    {
        if (travelIcon == null) return null;
        var image = Rect("Native movement footprint", row).gameObject.AddComponent<RawImage>();
        image.texture = travelIcon.texture;
        var uv = DataUtility.GetOuterUV(travelIcon);
        // Use the central footprint of the native radial travel button.
        image.uvRect = new UnityEngine.Rect(Mathf.Lerp(uv.x, uv.z, .25f), Mathf.Lerp(uv.y, uv.w, .28f),
            (uv.z - uv.x) * .49f, (uv.w - uv.y) * .47f);
        image.raycastTarget = false;
        Place(image.rectTransform, 1, .5f, 1, .5f, -135, -2, -124, 16);
        return image.rectTransform;
    }

    private Dictionary<int, int?> ReadLegDistances(List<int> stops, int next)
    {
        var result = new Dictionary<int, int?>();
        if (stops.Count == 0) return result;
        int day = Calendar.Instance?.DayStamp ?? -1;
        if (missionLegDay != day)
        {
            missionLegCosts.Clear();
            missionLegDay = day;
        }
        int previous = routeLoop && stops.Count > 1 ? stops[^1] : -1;
        foreach (int i in stops)
        {
            if (previous >= 0 || i == next)
            {
                int? cost = null;
                string destinationId = route[i];
                string originId = i == next ? caravan?.curNode?.GetUID() : route[previous];
                try
                {
                    if (originId != null && !missionLegCosts.TryGetValue((originId, destinationId), out cost))
                    {
                        if (originId == destinationId) cost = 0;
                        else
                        {
                            var origin = i == next ? caravan?.curNode : Node.FindByUID(originId);
                            var destination = Node.FindByUID(destinationId);
                            if (origin != null && destination != null)
                            {
                                int distance = origin.GetDistanceDynamic(destination);
                                if (distance > 0 && distance < int.MaxValue) cost = distance;
                            }
                        }
                        missionLegCosts[(originId, destinationId)] = cost;
                    }
                }
                catch (Exception error) { ReportInterfaceReadError($"movement to {route[i]}", error); }
                result[i] = cost;
            }
            previous = i;
        }
        return result;
    }

    /**
        <summary>Lists discovered settlements for insertion at the selected position in the itinerary.</summary>
    */
    private void OpenMarketPicker(Insertion insertion)
    {
        ClosePicker();
        CancelRouteDrag();
        var nodes = Node.GetPool();
        var candidates = new List<(string Uid, string Name)>();
        var seen = new HashSet<string>();
        if (nodes != null)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (node == null || !node.IsSettlement() || !node.IsSeen() || !node.IsAvailableInOpenWorld ||
                    !node.HasLocalMarket() || !node.IsMarketEnabled()) continue;
                string uid = node.GetUID();
                if (!string.IsNullOrEmpty(uid) && seen.Add(uid)) candidates.Add((uid, SettlementName(uid)));
            }
        }
        candidates.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        marketPicker = Rect("Market picker", cursus);
        Place(marketPicker, 0, 0, 1, 1);
        var content = Parchment(marketPicker);
        Header(content, "Choose market · " + insertion, ClosePicker);
        if (candidates.Count == 0)
        {
            var message = Label(content, "No discovered markets", 17, Ink);
            Place(message.rectTransform, 0, 1, 1, 1, 18, -103, -18, -54);
            return;
        }
        int index = insertion == Insertion.Start ? 0 : insertion == Insertion.End ? route.Count :
            route.IndexOf(ComitatusMarker) + 1;
        var list = Scroll(content, 56, 0, candidates.Count * 34, out _);
        for (int i = 0; i < candidates.Count; i++)
        {
            var choice = candidates[i];
            var button = Button(list, choice.Name, () =>
            {
                route.Insert(index, choice.Uid);
                RouteEdited();
                ClosePicker();
                BuildRouteRows();
                routeScroll.verticalNormalizedPosition = insertion == Insertion.End ? 0 : 1;
                log.LogInfo($"QUAESTOR_INTERFACE inserted market={choice.Uid} at={index} mode={insertion}");
            });
            Place(button, 0, 1, 1, 1, 0, -(i + 1) * 34 + 2, 0, -i * 34);
            var text = Label(button, choice.Name, 16, Paper);
            Place(text.rectTransform, 0, 0, 1, 1, 10, 0, -8, 0);
        }
    }

    private void ClosePicker()
    {
        if (marketPicker == null) return;
        marketPicker.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(marketPicker.gameObject);
        marketPicker = null;
    }
}
