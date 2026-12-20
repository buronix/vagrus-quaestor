using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using Vagrus;
using Vagrus.Data;

namespace VagrusQuaestor;

/**
    <summary>Loads Quaestor's campaign interface and optional local trade diagnostics.</summary>
*/
[BepInPlugin(PluginId, "Vagrus Quaestor", "0.4.0")]
public sealed partial class TradeDiagnostics : BasePlugin
{
    // BepInEx uses the plugin ID as the configuration key. Keep it stable across releases.
    private const string PluginId = "local.vagrus.quaestor";
    private static readonly JsonSerializerOptions TraceJson = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    private static TradeDiagnostics active;
    private readonly Dictionary<string, int> errorCounts = new();
    private readonly HashSet<string> pricingEntries = new();
    private readonly Dictionary<string, string> lastSnapshots = new();
    private readonly string session = Guid.NewGuid().ToString("N");
    private bool observing;
    private int gameThread;
    private int threadSkips;
    private int reentrantSkips;
    private int hookAttempts;
    private int hooksInstalled;
    private int lastObservedDay = -1;
    private string lastObservedNode;
    private int sequence;
    private int operation;
    private int snapshotDay = -1;
    private int pricingDay = -1;
    private int pricingLimit;
    private bool pricingLimitReported;
    private StreamWriter sessionTrace;
    private bool mirrorLog;
    private bool traceMarketRefresh;
    private long sessionByteLimit, sessionBudget, sessionBytes;
    private bool sessionLimitReached;

    /**
        <summary>Registers the campaign interface and enables diagnostic observers only when the corresponding configuration flags are set.</summary>
    */
    public override void Load()
    {
        active = this;
        gameThread = Environment.CurrentManagedThreadId;
        var enabled = Config.Bind("Trace", "Enabled", false, "Enable observational commerce diagnostics. Restart to apply.").Value;
        var savedMarkets = Config.Bind("Trace", "SavedMarkets", true, "Record saved market products and observations when a campaign loads.").Value;
        var pricing = Config.Bind("Trace", "NativePricing", false, "Observe selected native price calculations. Enable after checking base market compatibility.").Value;
        var ledger = Config.Bind("Trace", "Ledger", true, "Record money and supply changes.").Value;
        var refresh = Config.Bind("Trace", "MarketRefresh", false, "Record market stock and prices before and after the game's quantity refresh.").Value;
        traceMarketRefresh = enabled && refresh;
        var persist = Config.Bind("Trace", "SaveSession", true, "Write structured records to a separate file for each launch.").Value;
        sessionByteLimit = Math.Max(1, Config.Bind("Trace", "MaxSessionMiB", 64,
            "Maximum size of the structured trace for one launch.").Value) * 1024L * 1024;
        sessionBudget = Math.Max(sessionByteLimit, Math.Max(1, Config.Bind("Trace", "SessionBudgetMiB", 512,
            "Total budget for Quaestor session traces. Old closed traces are pruned on launch.").Value) * 1024L * 1024);
        mirrorLog = Config.Bind("Trace", "MirrorLog", true, "Also write structured records to the BepInEx log. Used as a fallback if the session file is unavailable.").Value;
        pricingLimit = Math.Max(1, Config.Bind("Trace", "NativePricingLimitPerDay", 20000,
            "Maximum distinct pricing records per in-game day and load. A trace record announces the limit.").Value);

        if (Config.Bind("Interface", "Preview", true, "Show Cursus and Quaestorium. Restart to apply.").Value)
            InterfacePreview.Install(new Harmony(PluginId + ".interface"), Log,
                Config.Bind("Trace", "TabulaSnapshot", false, "Save the last completed Tabula calculation for local diagnosis.").Value,
                Config.Bind("Trace", "MissionsSnapshot", false, "Save active Journal objectives and their Missions destinations for local diagnosis.").Value,
                Config.Bind("Trace", "TabulaTiming", false, "Log completed Tabula planning and display times. Restart to apply.").Value);

        if (enabled)
        {
            if (persist) Observe("trace.open", OpenSessionTrace);
            RegisterHooks(new Harmony(PluginId), savedMarkets, pricing, ledger, refresh);
            Observe("trace.start", () => Record("traceStart", new { savedMarkets, pricing, ledger, refresh, persisted = sessionTrace != null }));
            Observe("compatibility.camera", AuditCameraOwners);
        }

        Log.LogInfo($"QUAESTOR_READY enabled={enabled} savedMarkets={enabled && savedMarkets} nativePricing={enabled && pricing} " +
            $"ledger={enabled && ledger} marketRefresh={enabled && refresh} sessionFile={sessionTrace != null} installed={hooksInstalled}/{hookAttempts}");
    }

    private void OpenSessionTrace()
    {
        string directory = Path.Combine(Paths.BepInExRootPath, "quaestor", "sessions");
        Directory.CreateDirectory(directory);
        try
        {
            int trimmed = SessionTraceRetention.Trim(directory, sessionBudget - sessionByteLimit);
            if (trimmed > 0) Log.LogInfo($"QUAESTOR_SESSION removed {trimmed} old closed traces");
        }
        catch (Exception error) { ReportError("trace.retention", error); }
        string path = Path.Combine(directory, session + ".jsonl");
        sessionTrace = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        sessionTrace.AutoFlush = true;
        Log.LogInfo($"QUAESTOR_SESSION path={path}");
    }

    /**
        <summary>Binds exact native overloads at observed read-only boundaries according to the enabled trace categories.</summary>
    */
    private void RegisterHooks(Harmony harmony, bool savedMarkets, bool pricing, bool ledger, bool refresh)
    {
        Patch<SaveGame>(harmony, "LoadCallback", savedMarkets ? nameof(BeforeLoadWithMarkets) : nameof(BeforeLoad), nameof(AfterLoad), typeof(SaveData));
        Patch<Caravan>(harmony, "EnterSettlement", null, nameof(AfterArrival), typeof(bool));
        Patch<Caravan>(harmony, "EnterSettlementEventCallBack", null, nameof(AfterArrival));
        Patch<Caravan>(harmony, "LeaveSettlement", nameof(BeforeDeparture), null, typeof(bool));
        Patch<Caravan>(harmony, "SubtractMovementPoints", nameof(BeforeMovement), nameof(AfterMovement), typeof(int));
        Patch<Calendar>(harmony, "NextDay", null, nameof(AfterNextDay));
        Patch<Camp>(harmony, "EndCamp", nameof(BeforeCampEnd), nameof(AfterCampEnd), typeof(int), typeof(int));
        Patch<MarketUI>(harmony, "RebuildMarketData", null, nameof(AfterMarketRebuild), typeof(bool));
        Patch<MarketUI>(harmony, "RefreshMarket", null, nameof(AfterMarketRefresh));
        Patch<MarketUI>(harmony, "ToggleMarketMass", nameof(BeforeStackToggle), nameof(AfterStackToggle));
        Patch<MarketUI>(harmony, "ShowFactions", null, nameof(AfterMarketRefresh));
        Patch<MarketUI>(harmony, "ShowCargo", null, nameof(AfterMarketCargo));
        Patch<Node>(harmony, "GenerateMarket", null, nameof(AfterMarketGeneration), typeof(int));
        Patch<MarketUI>(harmony, "ButtonSell", nameof(BeforeMarketSellButton), null, typeof(int));
        Patch<Caravan>(harmony, "OpenMarketQtyUI", nameof(BeforeNativeQuantityOpen), null,
            typeof(Vagrus.UI.GoodsDrag), typeof(Il2CppSystem.Action), typeof(CargoAction));
        Patch<Caravan>(harmony, "CloseMarketQtyUI", nameof(BeforeNativeQuantityClose), null, typeof(bool));
        Patch<Caravan>(harmony, "Sell", nameof(BeforeCaravanSell), null, typeof(Goods), typeof(int), typeof(int), typeof(bool));
        Patch<Caravan>(harmony, "Sell", nameof(BeforeCaravanSlotSell), null,
            typeof(Goods), typeof(int), typeof(int), typeof(CargoSlotWithState), typeof(bool));
        Patch<MarketQtyUI>(harmony, "UpdatePrices", null, nameof(AfterQuote), typeof(bool));
        Patch<MarketQtyUI>(harmony, "UpdateValues", null, nameof(AfterQuoteValues));
        Patch<MarketQtyUI>(harmony, "InputOnValueChange", null, nameof(AfterQuoteInput), typeof(string));
        Patch<MarketQtyUI>(harmony, "ButtonChangeQty", null, nameof(AfterQuoteInput), typeof(int));
        Patch<MarketQtyUI>(harmony, "ButtonClose", nameof(BeforeQuoteClose), null);
        Patch<MarketQtyUI>(harmony, "ButtonCheck", nameof(BeforeQuoteConfirm), nameof(AfterQuoteConfirm));
        Patch<MarketUI>(harmony, "TradeProduct", nameof(BeforeTrade), nameof(AfterTrade), typeof(MarketRowData), typeof(int), typeof(bool));
        Patch<MarketUI>(harmony, "QtyBuyCallBack", nameof(BeforeBuyCallback), nameof(AfterQuantityCallback));
        Patch<MarketUI>(harmony, "QtySellCallBack", nameof(BeforeSellCallback), nameof(AfterQuantityCallback));
        Patch<TaskInstance>(harmony, "Take", null, nameof(AfterTaskTake));
        Patch<TaskInstance>(harmony, "TurnIn", nameof(BeforeTaskTurnIn), nameof(AfterTaskTurnIn));
        Patch<TaskInstance>(harmony, "Complete", null, nameof(AfterTaskComplete), typeof(bool));
        Patch<TaskInstance>(harmony, "Fail", null, nameof(AfterTaskFail), typeof(bool), typeof(bool), typeof(int));
        Patch<GameEvent>(harmony, "Trigger", null, nameof(AfterEvent),
            typeof(GameEvent), typeof(Node), typeof(Il2CppSystem.Action), typeof(int), typeof(bool), typeof(bool));

        if (pricing)
        {
            Patch<MarketUI>(harmony, "UpdateGoodsPrice", nameof(BeforeProductPrice), nameof(AfterProductPrice),
                typeof(MarketProduct), typeof(int), typeof(bool), typeof(bool));
            Patch<MarketTweak>(harmony, "GetSellPrice", null, nameof(AfterNativeSellPrice),
                typeof(int), typeof(Node), typeof(string), typeof(bool), typeof(SourceLevelCategory), typeof(int), typeof(bool));
            Patch<MarketTweak>(harmony, "GetLocalPriceGoods", null, nameof(AfterNativeLocalPrice),
                typeof(Node), typeof(string), typeof(int), typeof(bool), typeof(Il2CppSystem.Collections.Generic.List<ConditionEntry>),
                typeof(Il2CppSystem.Collections.Generic.List<ConditionEntry>), typeof(SourceLevelCategory), typeof(SettlementType),
                typeof(int), typeof(WareRarity), typeof(float), typeof(float), typeof(float), typeof(bool));
        }

        if (refresh)
        {
            Patch<Node>(harmony, "RefreshProductQtys", nameof(BeforeMarketQuantityRefresh), nameof(AfterMarketQuantityRefresh), typeof(int), typeof(int));
            Patch<MarketTweak>(harmony, nameof(MarketTweak.GetLocalQtyGoods), null, nameof(AfterNativeMarketQuantity),
                typeof(Node), typeof(string), typeof(int), typeof(bool), typeof(Il2CppSystem.Collections.Generic.List<ConditionEntry>),
                typeof(Il2CppSystem.Collections.Generic.List<ConditionEntry>), typeof(SourceLevelCategory), typeof(SettlementType),
                typeof(WareRarity), typeof(bool), typeof(bool), typeof(int));
        }

        if (ledger)
        {
            Patch<Caravan>(harmony, "AddMoney", nameof(BeforeMoney), nameof(AfterMoney), typeof(int), typeof(bool));
            Patch<Caravan>(harmony, "AddSupply", nameof(BeforeSupply), nameof(AfterSupply), typeof(int));
            Patch<Faction>(harmony, "AddReputation", nameof(BeforeReputation), nameof(AfterReputation), typeof(int), typeof(bool));
        }
    }

    /**
        <summary>Installs exact native observers and verifies that other Harmony patch owners remain intact.</summary>
    */
    private void Patch<T>(Harmony harmony, string name, string before, string after, params Type[] parameters)
    {
        string target = $"{typeof(T).Name}.{name}";
        hookAttempts++;
        MethodInfo original = null;
        string[] previousOwners = Array.Empty<string>();
        try
        {
            original = AccessTools.DeclaredMethod(typeof(T), name, parameters)
                ?? throw new MissingMethodException(typeof(T).FullName, name);
            previousOwners = ForeignPatches(original);
            harmony.Patch(original, prefix: ObserverMethod(before), postfix: ObserverMethod(after));
            var patches = Harmony.GetPatchInfo(original);
            if (patches == null ||
                (before != null && !patches.Prefixes.Any(p => p.owner == PluginId && p.PatchMethod.Name == before)) ||
                (after != null && !patches.Postfixes.Any(p => p.owner == PluginId && p.PatchMethod.Name == after)))
                throw new InvalidOperationException("Harmony did not report all requested observers.");
            AuditOwners(target, original, previousOwners);
            hooksInstalled++;
            Log.LogInfo($"QUAESTOR_HOOK {target} shared={string.Join(",", previousOwners)}");
        }
        catch (Exception error)
        {
            ReportError("hook:" + target, error);
            try
            {
                if (original != null && Harmony.GetPatchInfo(original)?.Owners.Contains(PluginId) == true)
                    harmony.Unpatch(original, HarmonyPatchType.All, PluginId);
                if (original != null) AuditOwners(target, original, previousOwners);
            }
            catch (Exception cleanupError) { ReportError("hook.cleanup:" + target, cleanupError); }
        }
    }

    private static HarmonyMethod ObserverMethod(string name) =>
        name == null ? null : new HarmonyMethod(typeof(TradeDiagnostics), name) { priority = Priority.Last };

    private static string[] ForeignPatches(MethodBase method)
    {
        var patches = Harmony.GetPatchInfo(method);
        if (patches == null) return Array.Empty<string>();
        static IEnumerable<string> Describe(IEnumerable<Patch> entries, string kind) => entries
            .Where(patch => patch.owner != PluginId)
            .Select(patch => $"{kind}:{patch.owner}:{patch.PatchMethod.DeclaringType?.Name}.{patch.PatchMethod.Name}:{patch.priority}");
        return Describe(patches.Prefixes, "prefix").Concat(Describe(patches.Postfixes, "postfix"))
            .Concat(Describe(patches.Transpilers, "transpiler")).Concat(Describe(patches.Finalizers, "finalizer"))
            .OrderBy(value => value, StringComparer.Ordinal).ToArray();
    }

    private void AuditOwners(string target, MethodBase original, string[] previous)
    {
        var current = ForeignPatches(original);
        if (!previous.SequenceEqual(current))
            Log.LogWarning($"QUAESTOR_COMPAT target={target} previousOwners={string.Join(",", previous)} currentOwners={string.Join(",", current)}");
    }

    private void AuditCameraOwners()
    {
        foreach (var name in new[] { "Awake", "Update", "ActualMaxZoom" })
        {
            var method = AccessTools.DeclaredMethod(typeof(MainCamera), name, Type.EmptyTypes)
                ?? throw new MissingMethodException(typeof(MainCamera).FullName, name);
            Log.LogInfo($"QUAESTOR_COMPAT target=MainCamera.{name} patches={string.Join(",", ForeignPatches(method))}");
        }
    }

    // Keep diagnostic callbacks on the Unity thread and let the original game method own its arguments and result.
    /**
        <summary>Reads game-owned state on the Unity thread, isolating reentrant and failed observations.</summary>
    */
    private void Observe(string source, Action read)
    {
        if (Environment.CurrentManagedThreadId != gameThread)
        {
            if (Interlocked.Increment(ref threadSkips) == 1)
                Log.LogWarning($"QUAESTOR_SKIPPED source={source} reason=off-game-thread");
            return;
        }
        if (observing)
        {
            reentrantSkips++;
            return;
        }
        observing = true;
        try { read(); }
        catch (Exception error) { ReportError(source, error); }
        finally { observing = false; }
    }

    private void ReportError(string source, Exception error, string context = null)
    {
        int count = errorCounts.TryGetValue(source, out int seen) ? seen + 1 : 1;
        errorCounts[source] = count;
        if (count == 1 || count == 10 || count % 100 == 0)
            Log.LogWarning($"QUAESTOR_ERROR source={source} count={count} lastDay={lastObservedDay} lastNode={lastObservedNode} " +
                $"lastSeq={sequence} context={context ?? "-"} {error}");
    }

    private T Read<T>(string source, Func<T> read, string context = null)
    {
        try { return read(); }
        catch (Exception error) { ReportError(source, error, context); return default; }
    }

    private void ReportHealth(string phase) => Log.LogInfo(
        $"QUAESTOR_HEALTH phase={phase} seq={sequence} hooks={hooksInstalled}/{hookAttempts} " +
        $"errors={string.Join(",", errorCounts.Select(entry => $"{entry.Key}:{entry.Value}"))} " +
        $"reentrantSkips={reentrantSkips} threadSkips={threadSkips}");

    private static Caravan CaravanNow => Caravan.game?.caravan;
    private static int DayStamp => Calendar.Instance?.DayStamp ?? -1;

    /**
        <summary>Writes a structured diagnostic record within the configured session budget.</summary>
    */
    private void Record(string kind, object data)
    {
        lastObservedDay = Read("context.day", () => (int?)DayStamp) ?? -1;
        lastObservedNode = Read("context.node", () => CaravanNow?.curNode?.GetUID());
        string line = JsonSerializer.Serialize(new
        {
            schema = 2,
            session,
            seq = ++sequence,
            frame = Time.frameCount,
            dayStamp = lastObservedDay,
            node = lastObservedNode,
            kind,
            data
        }, TraceJson);
        if (sessionTrace != null)
        {
            try
            {
                long bytes = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                if (sessionBytes + bytes <= sessionByteLimit)
                {
                    sessionTrace.WriteLine(line);
                    sessionBytes += bytes;
                }
                else
                {
                    sessionLimitReached = true;
                    sessionTrace.Dispose();
                    sessionTrace = null;
                    Log.LogInfo($"QUAESTOR_SESSION reached the {sessionByteLimit / (1024 * 1024)} MiB trace limit");
                }
            }
            catch (Exception error)
            {
                ReportError("trace.write", error);
                var failedTrace = sessionTrace;
                sessionTrace = null;
                try { failedTrace?.Dispose(); }
                catch (Exception closeError) { ReportError("trace.close", closeError); }
            }
        }
        if (mirrorLog || (sessionTrace == null && !sessionLimitReached)) Log.LogInfo("QUAESTOR " + line);
    }

    // Keep the last snapshot for each caller-provided key on the current game day.
    private void RecordChanged(string kind, string key, object data)
    {
        int day = DayStamp;
        if (snapshotDay != day)
        {
            snapshotDay = day;
            lastSnapshots.Clear();
        }
        string payload = JsonSerializer.Serialize(data, TraceJson);
        string snapshot = $"{day}:{kind}:{key}";
        if (lastSnapshots.TryGetValue(snapshot, out var previous) && previous == payload) return;
        lastSnapshots[snapshot] = payload;
        Record(kind, data);
    }

    private void RecordPricing(string kind, object data)
    {
        if (pricingDay != DayStamp)
        {
            pricingDay = DayStamp;
            pricingEntries.Clear();
            pricingLimitReported = false;
        }
        if (pricingEntries.Count >= pricingLimit)
        {
            if (!pricingLimitReported) Record("pricingLimit", new { limit = pricingLimit });
            pricingLimitReported = true;
            return;
        }
        if (pricingEntries.Add(kind + JsonSerializer.Serialize(data, TraceJson))) Record(kind, data);
    }

    private static void AfterArrival(Caravan __instance) => active.Boundary("arrival", __instance);
    private static void BeforeDeparture(Caravan __instance) => active.Boundary("departure", __instance);
    private static void AfterNextDay() => active.Boundary("nextDay");
    private static void BeforeMovement(Caravan __instance, out (int Move, int March) __state)
    {
        (int, int) values = (-1, -1);
        active.Observe("movement.before", () => values = (__instance.GetMove(), __instance.GetMarch()));
        __state = values;
    }

    private static void AfterMovement(Caravan __instance, [HarmonyArgument(0)] int requestedMovement, (int Move, int March) __state) =>
        active.Observe("movement.after", () => active.Record("movement", new
        { requested = requestedMovement, moveBefore = __state.Move, marchBefore = __state.March, moveAfter = __instance.GetMove(), marchAfter = __instance.GetMarch() }));
    private static void BeforeCampEnd([HarmonyArgument(0)] int consumptionRation, [HarmonyArgument(1)] int defenceMode) =>
        active.Observe("camp.before", () =>
        {
            active.Record("campOptions", new { consumptionRation = consumptionRation, defenceMode = defenceMode });
            active.CaptureCaravan("camp.before", CaravanNow);
        });
    private static void AfterCampEnd() => active.Boundary("camp.after");

    private static void AfterEvent([HarmonyArgument(0)] GameEvent gameEvent, [HarmonyArgument(1)] Node eventNode, [HarmonyArgument(5)] bool resumedFromSave) =>
        active.Observe("event", () => active.Record("event", new
        { name = gameEvent?.GetName(), title = gameEvent?.title, eventNode = eventNode?.GetUID(), resumedFromSave = resumedFromSave }));

    private static void AfterTaskTake(TaskInstance __instance, bool __result) =>
        active.Observe("task.take", () =>
        {
            if (!__instance.IsTradeTask()) return;
            active.Record("taskTake", new { result = __result, task = TaskData(__instance) });
            active.CaptureCaravan("task.take", CaravanNow);
        });

    private static void BeforeTaskTurnIn(TaskInstance __instance) =>
        active.Observe("task.turnIn.before", () =>
        {
            active.Record("taskTurnIn", new { phase = "before", task = TaskData(__instance) });
            active.CaptureCaravan("task.turnIn.before", CaravanNow);
        });

    private static void AfterTaskTurnIn(TaskInstance __instance, bool __result) =>
        active.Observe("task.turnIn.after", () =>
        {
            active.Record("taskTurnIn", new { phase = "after", result = __result, task = TaskData(__instance) });
            active.CaptureCaravan("task.turnIn.after", CaravanNow);
        });

    private static void AfterTaskComplete(TaskInstance __instance, [HarmonyArgument(0)] bool directFromEvent) =>
        active.Observe("task.complete", () =>
        {
            if (!__instance.IsTradeTask()) return;
            active.Record("taskComplete", new { directFromEvent = directFromEvent, task = TaskData(__instance) });
            active.CaptureCaravan("task.complete", CaravanNow);
        });

    private static void AfterTaskFail(TaskInstance __instance, [HarmonyArgument(0)] bool directFromEvent, [HarmonyArgument(1)] bool giveUp, [HarmonyArgument(2)] int missingWorth) =>
        active.Observe("task.fail", () =>
        {
            if (!__instance.IsTradeTask()) return;
            active.Record("taskFail", new { directFromEvent = directFromEvent, giveUp = giveUp, missingWorth = missingWorth, task = TaskData(__instance) });
            active.CaptureCaravan("task.fail", CaravanNow);
        });
}
