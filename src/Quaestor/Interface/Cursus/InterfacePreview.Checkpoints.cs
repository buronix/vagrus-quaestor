using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Vagrus;
using static VagrusQuaestor.TradeItinerary;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    /**
        <summary>Captures route state while waiting for the game to finish writing its native save file.</summary>
    */
    private sealed class PendingRouteSave
    {
        public string PreviousFingerprint;
        public string ObservedFingerprint;
        public RouteCheckpointStore.Checkpoint Route;
        public float Expires;
        public bool AutoSave;
    }

    private readonly RouteCheckpointStore checkpointStore = new(Path.Combine(Paths.BepInExRootPath, "quaestor", "routes"));
    private readonly Dictionary<string, PendingRouteSave> pendingRouteSaves = new(StringComparer.OrdinalIgnoreCase);
    private string requestedLoadPath;
    private string loadedFingerprint;
    private bool routeLoadPending;
    private float nextCheckpointPoll;
    private string nativeSaveDataDirectory;
    private int checkpointSweepRequested;
    private int checkpointSweepRunning;

    /**
        <summary>Observes native save and load signatures so route state can be associated with the resulting save file.</summary>
    */
    private void InstallCheckpointHooks(Harmony harmony)
    {
        PatchInput(harmony, typeof(Game), "NewGame", nameof(BeforeNewCampaign), typeof(bool),
            typeof(Il2CppSystem.Action<SaveData>), typeof(SaveData));
        PatchSave(harmony, "Load", nameof(BeforeLoadRequest), null, typeof(string));
        PatchSave(harmony, "LoadAsync", nameof(BeforeLoadRequest), null, typeof(string), typeof(bool));
        PatchSave(harmony, "LoadCallback", null, nameof(AfterCheckpointLoad), typeof(SaveData));
        PatchSave(harmony, "Save", nameof(BeforeSaveRequest), nameof(AfterSaveRequest), typeof(string), typeof(bool),
            typeof(bool), typeof(bool), typeof(SaveData), typeof(Il2CppStructArray<byte>), typeof(Il2CppStructArray<int>));
        PatchSave(harmony, "FlushPendingSaves", null, nameof(AfterFlushSaves));
        try
        {
            var delete = AccessTools.DeclaredMethod(typeof(MainMenuUI), nameof(MainMenuUI.DeleteConfirm), Type.EmptyTypes)
                ?? throw new MissingMethodException(nameof(MainMenuUI.DeleteConfirm));
            harmony.Patch(delete, prefix: new HarmonyMethod(typeof(InterfacePreview), nameof(BeforeNativeDelete)),
                postfix: new HarmonyMethod(typeof(InterfacePreview), nameof(AfterNativeDelete)));
            log.LogInfo("QUAESTOR_ROUTE observing MainMenuUI.DeleteConfirm");
        }
        catch (Exception error) { log.LogWarning($"QUAESTOR_ROUTE could not observe native deletion: {error}"); }
        nativeSaveDataDirectory = Path.Combine(Application.persistentDataPath, "Data");
        ScheduleCheckpointSweep();
    }

    private static void BeforeNativeDelete(MainMenuUI __instance, out string __state)
    {
        __state = null;
        var preview = active;
        if (preview == null) return;
        try
        {
            string file = __instance.fileToDelete;
            if (string.IsNullOrEmpty(file)) return;
            string[] matches = Directory.GetDirectories(preview.nativeSaveDataDirectory, "SaveGame", SearchOption.AllDirectories);
            foreach (string root in matches)
            {
                string candidate = Path.Combine(root, Path.GetFileName(file));
                if (!File.Exists(candidate)) continue;
                if (__state != null)
                {
                    __state = null;
                    break;
                }
                __state = candidate;
            }
        }
        catch (Exception error) { preview.log.LogWarning($"QUAESTOR_ROUTE could not identify native deletion: {error}"); }
    }

    private static void AfterNativeDelete(string __state)
    {
        var preview = active;
        if (preview == null) return;
        string status = __state == null ? "unknown" : File.Exists(__state) ? "still present" : "removed";
        preview.log.LogInfo($"QUAESTOR_ROUTE native deletion confirmation status={status}");
        preview.ScheduleCheckpointSweep();
    }

    private void ScheduleCheckpointSweep()
    {
        Interlocked.Exchange(ref checkpointSweepRequested, 1);
        if (Interlocked.CompareExchange(ref checkpointSweepRunning, 1, 0) == 0)
            _ = Task.Run(RunCheckpointSweeps);
    }

    /**
        <summary>Reconciles external checkpoints against the native save inventory without modifying the game's own files.</summary>
    */
    private async Task RunCheckpointSweeps()
    {
        try
        {
            while (Interlocked.Exchange(ref checkpointSweepRequested, 0) != 0)
            {
                await Task.Delay(1500).ConfigureAwait(false);
                try
                {
                    var result = checkpointStore.Reconcile(nativeSaveDataDirectory, DateTime.UtcNow);
                    if (result is { } changes)
                        log.LogInfo($"QUAESTOR_ROUTE reconciled native={changes.Native} archived={changes.Archived} " +
                            $"restored={changes.Restored} expired={changes.Expired}");
                    else log.LogInfo("QUAESTOR_ROUTE skipped reconciliation while the native inventory was unavailable or changing");
                }
                catch (Exception error) { log.LogWarning($"QUAESTOR_ROUTE could not reconcile saved routes: {error}"); }
            }
        }
        finally
        {
            Interlocked.Exchange(ref checkpointSweepRunning, 0);
            if (Volatile.Read(ref checkpointSweepRequested) != 0) ScheduleCheckpointSweep();
        }
    }

    private void PatchSave(Harmony harmony, string method, string prefix, string postfix, params Type[] parameters)
    {
        try
        {
            var target = AccessTools.DeclaredMethod(typeof(SaveGame), method, parameters)
                ?? throw new MissingMethodException(nameof(SaveGame), method);
            harmony.Patch(target,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(InterfacePreview), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(InterfacePreview), postfix));
            log.LogInfo($"QUAESTOR_ROUTE observing SaveGame.{method}");
        }
        catch (Exception error) { log.LogWarning($"QUAESTOR_ROUTE could not hook {method}: {error}"); }
    }

    private static void BeforeNewCampaign(bool __0)
    {
        var preview = active;
        if (preview == null || !__0) return;
        preview.requestedLoadPath = null;
        preview.loadedFingerprint = null;
        preview.routeLoadPending = true;
    }

    private static void BeforeLoadRequest(SaveGame __instance, string __0)
    {
        var preview = active;
        if (preview == null) return;
        preview.requestedLoadPath = null;
        try { preview.requestedLoadPath = ResolveSavePath(__instance, __0); }
        catch (Exception error) { preview.log.LogWarning($"QUAESTOR_ROUTE could not resolve load request: {error}"); }
    }

    /**
        <summary>Resolves the loaded save path and verifies its header before restoring the external route checkpoint.</summary>
    */
    private static void AfterCheckpointLoad(SaveGame __instance, SaveData __0)
    {
        var preview = active;
        if (preview == null) return;
        preview.loadedFingerprint = null;
        preview.routeLoadPending = true;
        string requested = preview.requestedLoadPath;
        preview.requestedLoadPath = null;
        try
        {
            string embedded = __0?.file;
            string path = requested != null && File.Exists(requested) ? requested : ResolveSavePath(__instance, embedded, __0);
            if (path == null || !File.Exists(path))
            {
                preview.log.LogWarning("QUAESTOR_ROUTE could not resolve the loaded native save path");
                return;
            }

            // A requested path takes precedence for renamed files. Confirm the loaded header to reject a stale request.
            var header = __instance.LoadHeader(Path.GetFileName(path));
            if (header != null && __0 != null && !MatchesLoadedHeader(header, __0))
            {
                string embeddedPath = ResolveSavePath(__instance, embedded, __0);
                if (embeddedPath == null || string.Equals(embeddedPath, path, StringComparison.OrdinalIgnoreCase) ||
                    !File.Exists(embeddedPath) || !MatchesLoadedHeader(__instance.LoadHeader(Path.GetFileName(embeddedPath)), __0))
                {
                    preview.log.LogWarning("QUAESTOR_ROUTE selected file header did not match the loaded checkpoint");
                    return;
                }
                path = embeddedPath;
            }
            preview.loadedFingerprint = RouteCheckpointStore.FingerprintFile(path);
            preview.CheckWrittenRoute(path, preview.loadedFingerprint, confirmImmediately: true);
        }
        catch (Exception error) { preview.log.LogWarning($"QUAESTOR_ROUTE could not identify loaded checkpoint: {error}"); }
    }

    private static bool MatchesLoadedHeader(SaveHeader header, SaveData data) =>
        header != null && header.timestamp == data.timestamp && header.playtime == data.playtime && header.daystamp == data.daystamp;

    /**
        <summary>Captures a route snapshot before the native save, to be written separately after its fingerprint can be confirmed.</summary>
    */
    private static void BeforeSaveRequest(SaveGame __instance, string __0, bool __2, SaveData __4,
        out (string Path, PendingRouteSave Pending) __state)
    {
        __state = default;
        var preview = active;
        if (preview == null || preview.failed) return;
        try
        {
            string path = ResolveSavePath(__instance, __0, __4);
            if (path == null)
            {
                preview.log.LogWarning("QUAESTOR_ROUTE could not resolve native save destination");
                return;
            }
            string previousFingerprint = File.Exists(path) ? RouteCheckpointStore.FingerprintFile(path) : null;
            if (previousFingerprint != null)
                preview.CheckWrittenRoute(path, previousFingerprint, confirmImmediately: true);
            var checkpoint = preview.routeLoadPending
                ? preview.ReadRouteCheckpoint(preview.loadedFingerprint) ?? new RouteCheckpointStore.Checkpoint { Route = ComitatusMarker }
                : preview.routeProgress.Capture(preview.route, preview.routeLoop,
                    __4?.node ?? preview.caravan?.curNode?.GetUID(), __4?.settlement);
            if (!preview.routeLoadPending)
            {
                checkpoint.ListId = preview.selectedListId;
                checkpoint.ListRevision = preview.selectedListRevision;
                checkpoint.Trades = preview.CaptureTradeVisit(__4?.node ?? preview.CurrentActionMarket(),
                    __4?.daystamp ?? (Calendar.Instance?.DayStamp ?? -1), __4?.settlement ?? (preview.CurrentActionMarket() != null));
            }
            else if (checkpoint.Schema < RouteCheckpointStore.CurrentSchema && checkpoint.ListId == null)
            {
                try
                {
                    var legacy = new TradeItinerary(checkpoint.Route);
                    var entry = preview.routeLibrary.ImportDefault(legacy, checkpoint.Loop);
                    checkpoint.ListId = entry.Id;
                    checkpoint.ListRevision = CursusLibrary.Matches(entry, legacy, checkpoint.Loop) ? entry.Revision : 0;
                }
                catch (Exception error) { preview.log.LogWarning($"QUAESTOR_ROUTE legacy migration deferred: {error}"); }
            }
            __state = (path, new PendingRouteSave
            {
                PreviousFingerprint = previousFingerprint,
                Route = checkpoint,
                Expires = Time.realtimeSinceStartup + 20,
                AutoSave = __2
            });
        }
        catch (Exception error) { preview.log.LogWarning($"QUAESTOR_ROUTE could not capture save request: {error}"); }
    }

    private static void AfterSaveRequest(SaveGame __instance, bool __result, (string Path, PendingRouteSave Pending) __state)
    {
        var preview = active;
        if (__state.Path == null || preview == null) return;
        if (!__result)
        {
            preview.log.LogInfo("QUAESTOR_ROUTE native save request declined");
            return;
        }
        // Ambiguous overlapping writes are safer to leave unlinked than to assign to the wrong checkpoint.
        if (preview.pendingRouteSaves.ContainsKey(__state.Path))
        {
            preview.pendingRouteSaves[__state.Path] = new PendingRouteSave { Expires = __state.Pending.Expires };
            preview.log.LogWarning("QUAESTOR_ROUTE overlapping save requests; skipped ambiguous route association");
            return;
        }
        preview.pendingRouteSaves.Add(__state.Path, __state.Pending);
        preview.log.LogInfo($"QUAESTOR_ROUTE queued checkpoint auto={__state.Pending.AutoSave}");
        if (!__instance.IsSaveLoopRunning)
            preview.CheckWrittenRouteFile(__state.Path, confirmImmediately: true);
    }

    private static void AfterFlushSaves(SaveGame __instance)
    {
        var preview = active;
        if (preview == null || __instance.IsSaveLoopRunning) return;
        foreach (string path in new List<string>(preview.pendingRouteSaves.Keys))
            preview.CheckWrittenRouteFile(path, confirmImmediately: true);
    }

    private static string ResolveSavePath(SaveGame game, string file, SaveData data = null)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        if (Path.IsPathRooted(file)) return Path.GetFullPath(file);
        string resolved = game.GetSaveFilePath(file, data);
        if (!string.IsNullOrWhiteSpace(resolved) && Path.IsPathRooted(resolved)) return Path.GetFullPath(resolved);

        // The exported Windows installation uses mode directories under Data. A name alone is accepted only if unique.
        if (Path.GetFileName(file) != file) return null;
        string dataDirectory = Path.Combine(Application.persistentDataPath, "Data");
        if (!Directory.Exists(dataDirectory)) return null;
        string match = null;
        foreach (string directory in Directory.EnumerateDirectories(dataDirectory))
        {
            string candidate = Path.Combine(directory, "SaveGame", file);
            if (!File.Exists(candidate)) continue;
            if (match != null) return null;
            match = candidate;
        }
        return match;
    }

    // The native save call can return while its queued file write is still in progress.
    private void PollRouteSaves()
    {
        if (pendingRouteSaves.Count == 0 || Time.realtimeSinceStartup < nextCheckpointPoll) return;
        nextCheckpointPoll = Time.realtimeSinceStartup + .25f;
        foreach (var (path, pending) in new List<KeyValuePair<string, PendingRouteSave>>(pendingRouteSaves))
        {
            if (Time.realtimeSinceStartup >= pending.Expires)
            {
                pendingRouteSaves.Remove(path);
                if (pending.Route != null) log.LogWarning("QUAESTOR_ROUTE timed out waiting for a changed native save");
                continue;
            }
            CheckWrittenRouteFile(path);
        }
    }

    private void CheckWrittenRouteFile(string path, bool confirmImmediately = false)
    {
        if (!pendingRouteSaves.TryGetValue(path, out var pending) || pending.Route == null || !File.Exists(path)) return;
        try { CheckWrittenRoute(path, RouteCheckpointStore.FingerprintFile(path), confirmImmediately); }
        catch (IOException) { /* The native writer may still have the file open. */ }
        catch (Exception error)
        {
            pendingRouteSaves.Remove(path);
            log.LogWarning($"QUAESTOR_ROUTE could not store saved route: {error}");
        }
    }

    private void CheckWrittenRoute(string path, string fingerprint, bool confirmImmediately = false)
    {
        if (!pendingRouteSaves.TryGetValue(path, out var pending) || pending.Route == null ||
            fingerprint == pending.PreviousFingerprint) return;
        // Wait for two matching reads when no native completion or successful load has confirmed the file.
        if (!confirmImmediately && pending.ObservedFingerprint != fingerprint)
        {
            pending.ObservedFingerprint = fingerprint;
            return;
        }
        checkpointStore.Write(fingerprint, pending.Route);
        pendingRouteSaves.Remove(path);
        log.LogInfo($"QUAESTOR_ROUTE saved checkpoint {fingerprint[..12]} auto={pending.AutoSave}");
        if (pending.PreviousFingerprint != null) ScheduleCheckpointSweep();
    }

    private void ApplyLoadedRoute()
    {
        if (!routeLoadPending) return;
        routeLoadPending = false;
        string fingerprint = loadedFingerprint;
        var checkpoint = ReadRouteCheckpoint(fingerprint);
        CancelRouteDrag();
        ClosePicker();
        CloseRouteDialogs();
        CloseLocalOffers();
        ClearMissionsReturn();
        SetTradeTab(TradeTab.Tabula);
        ClearMarketBrowse();
        pendingMarketReview = null;
        ClearTradeRefresh();
        RestoreTradeVisit(checkpoint?.Trades);
        lotPrices.Clear();
        missionLegCosts.Clear();
        resetTradeScroll = true;
        route.Clear();
        route.AddRange(new TradeItinerary(checkpoint?.Route ?? ComitatusMarker));
        routeLoop = checkpoint?.Loop ?? false;
        RestoreListAssociation(checkpoint);
        routeProgress.Reset(checkpoint?.PendingDeparture);
        currentMarketUid = null;
        routeOriginUid = null;
        displayedTradeRows = null;
        nextTradeRefresh = 0;
        if (root != null)
        {
            ApplyLoopAppearance();
            UpdateRouteSelector();
            BuildRouteRows();
            RefreshCurrentMarket();
        }
        log.LogInfo($"QUAESTOR_ROUTE loaded checkpoint {fingerprint?[..12] ?? "unknown"} linked={checkpoint != null} " +
            $"rows={route.Count} pendingDeparture={routeProgress.PendingDeparture ?? "none"}");
    }

    private RouteCheckpointStore.Checkpoint ReadRouteCheckpoint(string fingerprint)
    {
        try { return fingerprint == null ? null : checkpointStore.Read(fingerprint); }
        catch (Exception error)
        {
            log.LogWarning($"QUAESTOR_ROUTE could not read checkpoint: {error}");
            return null;
        }
    }
}
