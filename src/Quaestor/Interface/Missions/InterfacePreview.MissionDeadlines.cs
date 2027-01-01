using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private const string MissionDeadlineSetting = "MissionsShowDeadlines";
    private const string ExtendDeadlineTooltip = "Changes gameplay. Adds 30 days to the confirmed deadlines of this mission. Waiting objectives keep their dates.";
    private RectTransform extendDeadlinesTooltip;
    private readonly List<RectTransform> deadlineButtons = new();
    private Game deadlineGame;
    private List<MissionDeadline> missionDeadlines = new();
    private readonly Dictionary<IntPtr, int> missionWaitDays = new();
    private int missionTimerDay;

    private readonly record struct MissionDeadline(int Due, string Title, IntPtr Journal, IntPtr RootJournal,
        ScheduledEventAction Scheduled)
    {
        internal IntPtr Pointer => Scheduled.Pointer;
    }

    private void BuildMissionDeadlineTooltip()
    {
        extendDeadlinesTooltip = Surface(missionsPage, "Deadline extension tooltip", Ink, false);
        Place(extendDeadlinesTooltip, 1, 1, 1, 1, -424, -70, -16, -2);
        var tooltip = Label(extendDeadlinesTooltip, ExtendDeadlineTooltip, 15, Paper, TextAnchor.MiddleCenter);
        tooltip.enableWordWrapping = true;
        Place(tooltip.rectTransform, 0, 0, 1, 1, 10, 4, -10, -4);
        SetVisible(extendDeadlinesTooltip, false);
    }

    private void UpdateMissionDeadlineTooltip()
    {
        if (extendDeadlinesTooltip == null) return;
        var pointer = Input.mousePosition;
        bool show = quaestoriumOpen && tradeTab == TradeTab.Missions && !RouteLibraryModal &&
            RectTransformUtility.RectangleContainsScreenPoint(missionsScroll.viewport, pointer) &&
            deadlineButtons.Any(button => RectTransformUtility.RectangleContainsScreenPoint(button, pointer));
        if (show) extendDeadlinesTooltip.SetAsLastSibling();
        SetVisible(extendDeadlinesTooltip, show);
    }

    /** <summary>Reads story waits and, when enabled, deadlines from the live scheduler.</summary> */
    private void RefreshMissionTimers()
    {
        missionTimerDay = Calendar.Instance?.DayStamp ?? -1;
        missionDeadlines = new List<MissionDeadline>();
        missionWaitDays.Clear();
        try
        {
            missionDeadlines = ReadMissionDeadlines(missionTimerDay, ReadMenuToggle(MissionDeadlineSetting), missionWaitDays);
        }
        catch (Exception error) { ReportInterfaceReadError("reading mission timers", error); }
    }

    /** <summary>Collects verified failures and optionally reads scheduled completions of active objectives.</summary> */
    private List<MissionDeadline> ReadMissionDeadlines(int today, bool includeDeadlines = true,
        Dictionary<IntPtr, int> waitDays = null)
    {
        var result = new List<MissionDeadline>();
        if (today <= 0) return result;
        if (deadlineGame == null) deadlineGame = UnityEngine.Object.FindObjectOfType<Game>();
        if (deadlineGame == null || deadlineGame.processingScheduledActions) return result;
        var scheduled = deadlineGame.scheduledEventActions;
        var journals = Journal.pool;
        for (int i = 0; scheduled != null && journals != null && i < scheduled.Count; i++)
        {
            var action = scheduled[i];
            if (action == null || action.fired || action.daystamp < today) continue;
            var journalAction = action.journalAction;
            string journalId = journalAction?.journalID;
            if (waitDays != null && !string.IsNullOrEmpty(journalId) &&
                MissionWaitRules.RemainingDays(today, action.daystamp, journalAction.afterdays,
                    journalAction.objective == JournalObjective.Completed && !journalAction.random &&
                    !journalAction.hide && !journalAction.remove) is int remaining &&
                journals.TryGetValue(journalId, out var waiting) && waiting != null &&
                (waiting.IsAssigned() || waiting.IsReady()) && !IsClosedJournalBranch(waiting))
            {
                if (!waitDays.TryGetValue(waiting.Pointer, out int earlier) || remaining < earlier)
                    waitDays[waiting.Pointer] = remaining;
            }
            if (!includeDeadlines || !MissionDeadlineRules.IsPending(action.daystamp, today)) continue;
            var variableAction = action.variableAction;
            string id = MissionDeadlineRules.JournalTarget(journalId,
                journalAction != null && journalAction.objective == JournalObjective.Failed && !journalAction.random &&
                !journalAction.hide && !journalAction.remove, variableAction?.prop, variableAction?.value,
                variableAction != null && variableAction.relation == SetRelation.Equal && !variableAction.random);
            if (id == null || !journals.TryGetValue(id, out var journal) || journal == null ||
                !(journal.IsAssigned() || journal.IsReady()) || IsClosedJournalBranch(journal)) continue;
            var rootJournal = journal.GetLevel1Journal() ?? journal;
            result.Add(new MissionDeadline(action.daystamp, rootJournal.GetTitle(), journal.Pointer, rootJournal.Pointer, action));
        }
        return result.OrderBy(item => item.Due).ToList();
    }

    /** <summary>Confirms the action and revalidates the live entries before updating native dates.</summary> */
    private void ConfirmMissionDeadlineExtension(IntPtr mission)
    {
        if (!CanChangeMissionDeadlines()) return;
        int today = Calendar.Instance?.DayStamp ?? -1;
        var pending = ReadMissionDeadlines(today).Where(deadline => deadline.RootJournal == mission).ToList();
        if (pending.Count == 0) return;
        string preview = string.Join("\n", pending.Take(2).Select(item =>
            $"{item.Due - today}d → {item.Due - today + MissionDeadlineRules.ExtensionDays}d"));
        if (pending.Count > 2) preview += $"\nAnd {pending.Count - 2} more";
        OpenRouteConfirmation("Extend deadline +30d?", $"This changes gameplay.\n{pending[0].Title}\n{preview}",
            () => ExtendMissionDeadlines(mission, today, pending), null);
    }

    private bool CanChangeMissionDeadlines() => quaestoriumOpen && tradeTab == TradeTab.Missions &&
        !NativeModalIsOpen(caravan) && ReadMenuToggle(MissionDeadlineSetting);

    private void ExtendMissionDeadlines(IntPtr mission, int today, List<MissionDeadline> confirmed)
    {
        if (!CanChangeMissionDeadlines() || today != Calendar.Instance?.DayStamp) return;
        var current = ReadMissionDeadlines(today).Where(deadline => deadline.RootJournal == mission).ToList();
        if (!confirmed.Select(item => (item.Pointer, item.Due)).SequenceEqual(current.Select(item => (item.Pointer, item.Due)))) return;
        int attempted = 0;
        try
        {
            foreach (var deadline in current)
            {
                attempted++;
                int extended = deadline.Due + MissionDeadlineRules.ExtensionDays;
                deadline.Scheduled.daystamp = extended;
                if (deadline.Scheduled.daystamp != extended) throw new InvalidOperationException("The game did not retain the new deadline.");
            }
        }
        catch
        {
            for (int i = attempted - 1; i >= 0; i--) current[i].Scheduled.daystamp = current[i].Due;
            throw;
        }
        nextMissionsRefresh = 0;
        log.LogInfo($"QUAESTOR_MISSIONS extended {current.Count} confirmed deadlines by {MissionDeadlineRules.ExtensionDays} days");
        RefreshMissions();
    }
}
