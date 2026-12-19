namespace VagrusQuaestor;

/**
    <summary>Completes the current itinerary occurrence when the caravan leaves its node.</summary>
*/
internal sealed class CursusProgress
{
    private string previousSettlement;
    public string PendingDeparture { get; private set; }

    public void Reset(string pendingDeparture = null)
    {
        PendingDeparture = pendingDeparture;
        previousSettlement = null;
    }

    /**
        <summary>Captures the origin before the native departure autosave can be queued.</summary>
    */
    public void BeginDeparture(TradeItinerary route, bool loop, string origin)
    {
        previousSettlement = origin;
        int next = route.NextStopIndex(loop);
        if (next >= 0 && route[next] == origin) PendingDeparture = origin;
    }

    /**
        <summary>Detects a settlement departure once and advances only the matching itinerary occurrence after the caravan changes nodes.</summary>
    */
    public string ObservePosition(TradeItinerary route, bool loop, string node, bool insideSettlement, out string departed)
    {
        departed = null;
        if (string.IsNullOrEmpty(node)) return null;
        if (previousSettlement != null && (!insideSettlement || node != previousSettlement))
            departed = previousSettlement;
        if (insideSettlement && node == PendingDeparture)
            PendingDeparture = null;
        else if (PendingDeparture == null && departed != null)
            BeginDeparture(route, loop, departed);

        previousSettlement = insideSettlement ? node : null;
        string origin = PendingDeparture;
        if (origin == null || node == origin) return null;
        PendingDeparture = null;
        return route.AdvancePastNext(origin, loop) ? origin : null;
    }

    /**
        <summary>Serializes a consistent sidecar checkpoint even if a save occurs before the next route observation.</summary>
    */
    public RouteCheckpointStore.Checkpoint Capture(TradeItinerary route, bool loop, string savedNode, bool? insideSettlement)
    {
        string pending = PendingDeparture;
        string savedRoute = string.Join(",", route);
        if (pending != null && !string.IsNullOrEmpty(savedNode))
        {
            if (savedNode != pending)
            {
                // A native save can capture the first travel node before the next caravan update.
                var snapshot = new TradeItinerary(savedRoute);
                snapshot.AdvancePastNext(pending, loop);
                savedRoute = string.Join(",", snapshot);
                pending = null;
            }
            else if (insideSettlement == true)
                pending = null;
        }
        return new RouteCheckpointStore.Checkpoint { Route = savedRoute, Loop = loop, PendingDeparture = pending };
    }
}
