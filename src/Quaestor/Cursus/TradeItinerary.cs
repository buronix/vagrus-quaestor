using System;
using System.Collections.Generic;

namespace VagrusQuaestor;

/**
    <summary>Stores the editable market order and the position of the caravan marker.</summary>
*/
internal sealed class TradeItinerary : List<string>
{
    public const string ComitatusMarker = "*";

    public TradeItinerary(string saved)
    {
        bool hasMarker = false;
        foreach (var stop in saved.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (stop == ComitatusMarker)
            {
                if (!hasMarker) Add(stop);
                hasMarker = true;
            }
            else Add(stop);
        }
        if (!hasMarker) Insert(0, ComitatusMarker);
    }

    public List<int> EffectiveStopIndices(bool loop = false)
    {
        // Comitatus marks route progress and does not separate visits to the same market.
        var stops = new List<int>();
        string previous = null;
        for (int i = 0; i < Count; i++)
        {
            string stop = this[i];
            if (stop == ComitatusMarker || stop == previous) continue;
            previous = stop;
            stops.Add(i);
        }
        // In a circuit the final and first market also touch. Keep their first list occurrence.
        if (loop && stops.Count > 1 && this[stops[0]] == this[stops[^1]]) stops.RemoveAt(stops.Count - 1);
        return stops;
    }

    /**
        <summary>Enumerates stops from the current marker, wrapping once when Loop is enabled.</summary>
    */
    public IEnumerable<int> UpcomingStopIndices(bool loop)
    {
        int marker = IndexOf(ComitatusMarker);
        var stops = EffectiveStopIndices(loop);
        foreach (int i in stops)
            if (i > marker) yield return i;
        if (loop)
            foreach (int i in stops)
                if (i < marker) yield return i;
    }

    public int NextStopIndex(bool loop)
    {
        foreach (int i in UpcomingStopIndices(loop)) return i;
        return -1;
    }

    /**
        <summary>Resolves the departure destination while the current settlement may still be the next listed stop.</summary>
    */
    public string NextDepartureDestination(bool loop, string departed)
    {
        foreach (int i in UpcomingStopIndices(loop))
            if (this[i] != departed) return this[i];
        return null;
    }

    /**
        <summary>Advances only the active occurrence whose settlement matches the completed departure.</summary>
    */
    public bool AdvancePastNext(string market, bool loop)
    {
        int next = NextStopIndex(loop);
        if (next < 0 || this[next] != market) return false;
        int marker = IndexOf(ComitatusMarker);
        Move(marker, marker < next ? next : next + 1);
        return true;
    }

    /**
        <summary>Moves one row while retaining the other itinerary entries in their order.</summary>
    */
    public void Move(int from, int to)
    {
        string stop = this[from];
        RemoveAt(from);
        Insert(to, stop);
    }
}
