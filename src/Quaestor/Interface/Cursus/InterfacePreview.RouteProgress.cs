using System;
using HarmonyLib;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private readonly CursusProgress routeProgress = new();

    /**
        <summary>Observes the native departure boundary to capture route progress before the autosave.</summary>
    */
    private void InstallRouteProgress(Harmony harmony)
    {
        try
        {
            var leave = AccessTools.DeclaredMethod(typeof(Caravan), "LeaveSettlement", new[] { typeof(bool) })
                ?? throw new MissingMethodException(nameof(Caravan), "LeaveSettlement");
            harmony.Patch(leave, prefix: new HarmonyMethod(typeof(InterfacePreview), nameof(BeforeCursusDeparture)));
            log.LogInfo("QUAESTOR_ROUTE observing Caravan.LeaveSettlement");
        }
        catch (Exception error) { ReportInterfaceReadError("observing Cursus departure", error); }
    }

    private static void BeforeCursusDeparture(Caravan __instance)
    {
        var preview = active;
        if (preview == null || preview.failed || preview.routeLoadPending) return;
        try
        {
            // The departure autosave can be queued inside LeaveSettlement, before the first road node.
            if (__instance.InSettlement())
                preview.routeProgress.BeginDeparture(preview.route, preview.routeLoop, __instance.curNode?.GetUID());
        }
        catch (Exception error) { preview.ReportInterfaceReadError("recording Cursus departure", error); }
    }

    /**
        <summary>Advances Cursus once on a departure and forwards the next valid settlement to Dux when enabled.</summary>
    */
    private void ObserveRouteProgress()
    {
        if (routeLoadPending) return;
        string node = caravan.curNode?.GetUID();
        bool inSettlement = caravan.InSettlement();
        if (missionsReturn.HasValue && !CanReturnToMissions(node, inSettlement))
        {
            ClearMissionsReturn();
            if (quaestoriumOpen && tradeTab == TradeTab.Missions) resetTradeScroll = true;
        }
        string completed = routeProgress.ObservePosition(route, routeLoop, node, inSettlement, out string departed);
        if (departed != null)
        {
            // Cursus can still point at the origin until the first road step.
            string destination = route.NextDepartureDestination(routeLoop, departed);
            if (destination != null && destination != node) SetDuxDepartureDestination(departed, destination);
        }
        if (completed == null) return;

        CancelRouteDrag();
        ClosePicker();
        if (root != null && cursusOpen) RefreshCurrentMarket(force: true);
        nextTradeRefresh = 0;
        int next = route.NextStopIndex(routeLoop);
        log.LogInfo($"QUAESTOR_ROUTE advanced departed={completed} node={node} next={(next < 0 ? "complete" : route[next])}");
    }

    private void RouteEdited()
    {
        routeProgress.Reset();
        nextTradeRefresh = 0;
        UpdateRouteSelector();
    }
}
