using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private readonly Dictionary<(string Origin, string Destination), int?> missionLegCosts = new();
    private int missionLegDay = -1;

    private Dictionary<string, int?> ReadMissionRouteTimes() =>
        ReadMarketTravel().ToDictionary(stop => stop.Market, stop => stop.Days);

    /**
        <summary>Projects movement and arrival days in the current Cursus order.</summary>
    */
    private List<MarketBrowse.Travel> ReadMarketTravel()
    {
        var travel = new List<MarketBrowse.Travel>();
        var stops = route.UpcomingStopIndices(routeLoop).ToList();
        if (stops.Count == 0) return travel;

        var distances = ReadLegDistances(stops, stops[0]);
        int remainingToday = caravan.GetMove();
        int dailyMovement = caravan.GetMaxMove();
        long? total = 0;
        int stopsAhead = 0;
        string local = CurrentActionMarket();
        var seenMarkets = new HashSet<string>();
        foreach (int i in stops)
        {
            total += distances.TryGetValue(i, out int? cost) ? cost : null;
            string market = route[i];
            if (i != stops[0] || market != local) stopsAhead++;
            if (seenMarkets.Add(market))
                travel.Add(new MarketBrowse.Travel(market, stopsAhead, total,
                    total.HasValue ? TradePlanner.EstimateTravelDays(total.Value, remainingToday, dailyMovement) : null));
        }
        return travel;
    }

    private static int? GetMissionRouteDays(string destination, IReadOnlyDictionary<string, int?> routeDays) =>
        destination != null && routeDays.TryGetValue(destination, out int? days) ? days : null;

    /**
        <summary>Shows a delivery deadline beside the estimated arrival and identifies destinations outside the route.</summary>
    */
    private static string FormatMissionTiming(int deadline, int? estimatedDays, bool onRoute)
    {
        string allowed = deadline >= 0 ? $"{deadline}d" : "—";
        string estimated = estimatedDays.HasValue ? $"~{estimatedDays}d" : onRoute ? "Unknown" : "Off route";
        return $"{allowed} / {estimated}";
    }

    private void LabelMissionAccept(RectTransform button, int deadline, int? estimatedDays)
    {
        bool late = deadline > 0 && estimatedDays > deadline;
        bool tight = TradePlanner.HasTightDeadline(deadline, estimatedDays);
        string text = late ? "Accept · ETA exceeds deadline" : tight ? "Accept · Tight deadline" : "Accept";
        var label = Label(button, text, 14, late || tight ? new Color(.98f, .81f, .47f) : Paper, TextAnchor.MiddleCenter);
        label.enableAutoSizing = true;
        label.fontSizeMin = 10;
        label.fontSizeMax = 14;
        label.overflowMode = TextOverflowModes.Overflow;
        Place(label.rectTransform, 0, 0, 1, 1, 4, 0, -4);
    }
}
