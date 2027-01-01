using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private RectTransform missionsPage, missionsRows;
    private ScrollRect missionsScroll;
    private TMPro.TMP_Text missionsStatus;
    private List<MissionsRow> displayedMissions;
    private float nextMissionsRefresh;
    private MissionObjectiveText missionObjectiveText;
    private MissionObjectiveText missionRegionText;
    private readonly Dictionary<string, string> missionPointsOfInterest = new(StringComparer.Ordinal);
    private PendingJournalSelection pendingJournalSelection;
    private (string Node, bool InSettlement, float Offset)? missionsReturn;
    private bool restoreMissionsScroll;

    private readonly record struct MissionLink(string JournalId, IntPtr Task);
    private readonly record struct MissionSite(string Location, MissionLink Mission, MissionLink Objective, string Title,
        string Detail, string Region = null, int Chapter = 0, int Order = 0, string ChapterContext = null, bool NamedSearchArea = false,
        IntPtr JournalPointer = default, IntPtr ChapterPointer = default);
    private readonly record struct MissionsRow(string Location, long? Movement, string Title, string Detail, MissionLink Link,
        int? DueIn = null, IntPtr DeadlineMission = default, int? WaitDays = null);

    private sealed class PendingJournalSelection
    {
        internal Journal Objective;
        internal Journal Mission;
        internal TaskInstance Task;
        internal BookType Tab;
        internal int NextFrame = Time.frameCount + 2;
        internal float Expires = Time.unscaledTime + 2;
        internal bool TabRequested;
        internal bool Expanded;
        internal bool Selected;
    }

    private void BuildMissionsPage(RectTransform window)
    {
        displayedMissions = null;
        missionsPage = Rect("Missions", window);
        Place(missionsPage, 0, 0, 1, 1, 16, 16, -16, -91);
        missionsStatus = Label(missionsPage, "", 15, Blue);
        Place(missionsStatus.rectTransform, 0, 1, 1, 1, 16, -28, -16, 0);
        missionsRows = Scroll(missionsPage, 34, 16, 0, out missionsScroll);
        BuildMissionDeadlineTooltip();
        SetVisible(missionsPage, false);
    }

    private void RefreshMissions()
    {
        if (Time.unscaledTime < nextMissionsRefresh) return;
        nextMissionsRefresh = Time.unscaledTime + 3;
        try
        {
            RefreshMissionTimers();
            var sites = ReadMissionSites();
            var travel = ReadMarketTravel();
            string local = CurrentActionMarket();
            if (local != null)
            {
                travel.RemoveAll(stop => stop.Market == local);
                travel.Insert(0, new MarketBrowse.Travel(local, 0, 0, 0));
            }
            var rows = new List<MissionsRow>();
            var displayedLocations = travel.Select(stop => stop.Market).ToHashSet();
            string currentNode = caravan.curNode?.GetUID();
            if (currentNode != null && missionPointsOfInterest.ContainsKey(currentNode) && displayedLocations.Add(currentNode))
                AddMissionGroup(rows, sites.Where(site => site.Location == currentNode), currentNode, 0,
                    $"{MissionLocationName(currentNode)} · Point of interest");
            foreach (var stop in travel)
                AddMissionGroup(rows, sites.Where(site => site.Location == stop.Market), stop.Market, stop.Movement);
            foreach (var destination in sites.Where(site => site.Location != null && !displayedLocations.Contains(site.Location))
                         .GroupBy(site => site.Location)
                         .OrderBy(group => missionPointsOfInterest.ContainsKey(group.Key))
                         .ThenBy(group => MissionLocationName(group.Key), StringComparer.CurrentCultureIgnoreCase))
            {
                string kind = missionPointsOfInterest.ContainsKey(destination.Key) ? " · Point of interest" : "";
                AddMissionGroup(rows, destination, destination.Key, null, $"{MissionLocationName(destination.Key)}{kind} · Off route");
            }
            foreach (var area in sites.Where(site => site.Region != null)
                         .GroupBy(site => site.Region).OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase))
                AddMissionGroup(rows, area, null, null, $"{(area.All(site => site.NamedSearchArea) ? "Search area" : "Region")} · {area.Key}");
            AddMissionGroup(rows, sites.Where(site => site.Location == null && site.Region == null), null, null, "No known location");
            missionsStatus.text = rows.Count == 0 ? "No active mission objectives." : "";
            RenderMissions(rows);
        }
        catch (Exception error)
        {
            missionsStatus.text = "Mission objectives are currently unavailable.";
            RenderMissions(new List<MissionsRow>());
            ReportInterfaceReadError("reading route missions", error);
        }
    }

    /**
        <summary>Collects visible Journal and active transport objectives, including known locations outside the route.</summary>
    */
    private List<MissionSite> ReadMissionSites()
    {
        var sites = new List<MissionSite>();
        if (missionObjectiveText == null) ReadMissionLocationNames();
        var journals = Journal.pool?.ToArray();
        var journalIds = traceMissionsSnapshot ? new Dictionary<IntPtr, (string Id, Journal Entry)>() : null;
        var objectives = new List<(string Id, Journal Entry, string Description, IReadOnlyList<MissionObjectiveText.InstructionLocation> Instructions)>();
        var recipients = new Dictionary<MissionObjectiveText.Handoff, HashSet<string>>();
        for (int i = 0; journals != null && i < journals.Length; i++)
        {
            try
            {
                var pair = journals[i];
                if (journalIds != null && pair.Value != null) journalIds[pair.Value.Pointer] = (pair.Key, pair.Value);
                if (string.IsNullOrEmpty(pair.Key) || !IsVisibleObjective(pair.Value)) continue;
                string description = pair.Value.GetDescription();
                var instructions = missionObjectiveText.Locations(description);
                objectives.Add((pair.Key, pair.Value, description, instructions));
                foreach (var instruction in instructions)
                {
                    if (instruction.Alternative || instruction.Recipient is not { } recipient || instruction.RecipientDestination == null) continue;
                    if (!recipients.TryGetValue(recipient, out var destinations)) recipients[recipient] = destinations = new();
                    destinations.Add(instruction.RecipientDestination);
                }
            }
            catch (Exception error) { ReportInterfaceReadError("reading a Journal objective", error); }
        }
        foreach (var (id, entry, description, instructions) in objectives)
        {
            try { AddJournalSite(sites, id, entry, description, instructions, recipients); }
            catch (Exception error) { ReportInterfaceReadError("resolving a Journal objective", error); }
        }
        var tasks = caravan.taskHolder?.instances;
        for (int i = 0; tasks != null && i < tasks.Count; i++)
        {
            try { AddTaskSites(sites, tasks[i]); }
            catch (Exception error) { ReportInterfaceReadError("reading an active task", error); }
        }
        if (journalIds is { Count: > 0 }) SaveMissionsSnapshot(journalIds, sites);
        return sites;
    }

    /**
        <summary>Indexes discovered settlements and named points of interest exposed by the native map.</summary>
    */
    private void ReadMissionLocationNames()
    {
        var names = new List<(string Name, string Id)>();
        var regions = new HashSet<string>();
        missionPointsOfInterest.Clear();
        var nodes = Node.GetPool();
        for (int i = 0; nodes != null && i < nodes.Count; i++)
        {
            try
            {
                var node = nodes[i];
                if (node == null || !node.IsSeen()) continue;
                if (node.Region?.GetName(false) is { Length: > 0 } region) regions.Add(region);
                bool settlement = node.IsSettlement();
                if (!settlement && (!node.IsPOI() || node.PoiType == POIType.HiddenByDefault)) continue;
                string id = node.GetUID();
                string name = node.GetName(false, false);
                if (string.IsNullOrEmpty(id) || string.IsNullOrWhiteSpace(name) || name == id) continue;
                names.Add((name, id));
                names.Add((node.GetName(true, true), id));
                if (!settlement) missionPointsOfInterest[id] = name;
            }
            catch (Exception error) { ReportInterfaceReadError("reading a mission map location", error); }
        }
        missionObjectiveText = new MissionObjectiveText(names);
        missionRegionText = new MissionObjectiveText(regions.Select(region => (region, region)));
    }

    private string MissionLocationName(string location) =>
        missionPointsOfInterest.TryGetValue(location, out string name) ? name : SettlementName(location);

    /**
        <summary>Associates an active Journal chapter with explicitly resolved locations or broader regions.</summary>
    */
    private void AddJournalSite(List<MissionSite> sites, string id, Journal entry, string description,
        IReadOnlyList<MissionObjectiveText.InstructionLocation> instructions,
        IReadOnlyDictionary<MissionObjectiveText.Handoff, HashSet<string>> recipients)
    {
        var mission = entry.GetLevel1Journal() ?? entry;
        if (mission.IsHidden()) return;
        string title = mission.GetTitle();
        if (string.IsNullOrWhiteSpace(title)) return;

        var (chapter, chapterEntry) = ReadMissionChapter(mission, entry);
        string exactNode = FixedLocation(entry.marker);
        bool hasActiveChildren = HasActiveJournalDescendant(entry, 0);
        bool searchArea = IsSearchArea(entry.marker);
        var link = new MissionSite(null, new MissionLink(null, mission.Pointer), new MissionLink(id, IntPtr.Zero),
            title, null, Chapter: chapter, Order: entry.order, JournalPointer: entry.Pointer,
            ChapterPointer: chapterEntry?.Pointer ?? IntPtr.Zero);

        foreach (var instruction in instructions)
        {
            string detail = instruction.Alternative ? "Alternative · " + instruction.Detail : instruction.Detail;
            if (instruction.Destination != null)
                AddAtLocation(instruction.Destination, detail);
            else if (!hasActiveChildren || exactNode != null || missionRegionText.Destinations(instruction.Detail).Count > 0)
                AddUndetermined(instruction.Detail, instruction);
        }
        if (instructions.Count == 0 && !hasActiveChildren)
            AddUndetermined(MissionObjectiveText.Clean(description));

        void AddAtLocation(string destination, string detail)
        {
            string context = null;
            if (chapterEntry != null && chapterEntry.Pointer != entry.Pointer && IsVisibleObjective(chapterEntry))
                context = string.Join("\n", missionObjectiveText.Locations(chapterEntry.GetDescription())
                    .Where(instruction => instruction.Destination == destination)
                    .Select(instruction => instruction.Detail).Distinct());
            // A named landmark can locate a search without revealing the marker's internal centre.
            if (searchArea && missionPointsOfInterest.ContainsKey(destination))
                detail = string.IsNullOrEmpty(detail) ? "Search area" : detail + " · Search area";
            sites.Add(link with { Location = destination, Detail = detail, ChapterContext = context });
        }

        void AddUndetermined(string detail, MissionObjectiveText.InstructionLocation instruction = default)
        {
            var namedRegions = missionRegionText.Destinations(detail);
            string destination = (!instruction.Alternative ? exactNode : null) ?? (!instruction.Alternative && !searchArea && namedRegions.Count == 0 &&
                instructions.All(instruction => instruction.Destination == null)
                ? FixedLocation(chapterEntry?.marker) : null);
            if (destination == null && !instruction.Alternative && !searchArea && namedRegions.Count == 0)
            {
                destination = MissionObjectiveText.DeliveryDestination(instruction, recipients);
                if (destination == null && chapterEntry != null && chapterEntry.Pointer != entry.Pointer &&
                    (chapterEntry.IsAssigned() || chapterEntry.IsReady()))
                    destination = missionObjectiveText.ChapterVenue(detail, chapterEntry.GetDescription());
            }
            if (instruction.Alternative) detail = "Alternative · " + detail;
            if (destination != null)
            {
                AddAtLocation(destination, detail);
                return;
            }

            var regions = namedRegions.Count > 0 ? namedRegions.ToArray() : ReadObjectiveRegions(entry);
            if (regions.Length == 0 && chapterEntry != null && chapterEntry.Pointer != entry.Pointer)
                regions = ReadObjectiveRegions(chapterEntry);
            if (regions.Length > 1)
            {
                var matching = new MissionObjectiveText(regions.Select(region => (region, region))).Destinations(detail);
                if (matching.Count > 0) regions = matching.ToArray();
            }

            if (searchArea)
            {
                detail = string.IsNullOrEmpty(detail) ? "Search area" : detail + " · Search area";
                if (regions.Length == 0 && MissionObjectiveText.NamedCampArea(description) is { Length: > 0 } area)
                {
                    sites.Add(link with { Region = area, Detail = detail, NamedSearchArea = true });
                    return;
                }
            }
            if (regions.Length == 0) sites.Add(link with { Detail = detail });
            else foreach (string region in regions) sites.Add(link with { Region = region, Detail = detail });
        }
    }

    private static string[] ReadObjectiveRegions(Journal entry)
    {
        var regions = entry.GetRegions();
        var names = new HashSet<string>();
        for (int i = 0; regions != null && i < regions.Count; i++)
        {
            string name = regions[i]?.GetName(false);
            if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
        }
        return names.ToArray();
    }

    private static bool HasActiveJournalDescendant(Journal entry, int depth)
    {
        if (depth >= 32) return false;
        var children = entry.children;
        for (int i = 0; children != null && i < children.Count; i++)
        {
            var child = children[i];
            if (child == null || child.IsHidden() || child.IsCompleted() || child.IsFailed()) continue;
            if (IsVisibleObjective(child) || HasActiveJournalDescendant(child, depth + 1)) return true;
        }
        return false;
    }

    /**
        <summary>Resolves a fixed, discovered destination while keeping random and radius markers as search areas.</summary>
    */
    private string FixedLocation(JournalMarker marker)
    {
        string destination = FixedMissionNode(marker);
        return !string.IsNullOrEmpty(destination) && marker.node.IsSeen() &&
            (marker.node.IsSettlement() || missionPointsOfInterest.ContainsKey(destination)) ? destination : null;
    }

    private static (int Number, Journal Entry) ReadMissionChapter(Journal mission, Journal entry)
    {
        var chapter = entry;
        for (int depth = 0; chapter != null && chapter.Pointer != mission.Pointer &&
             chapter.GetLevel() > 2 && depth < 32; depth++)
            chapter = chapter.parent;
        if (chapter == null || chapter.Pointer == mission.Pointer || chapter.GetLevel() != 2) return default;

        var chapters = mission.GetLevelSortedJournals(2);
        int number = 0;
        for (int i = 0; chapters != null && i < chapters.Count; i++)
        {
            var candidate = chapters[i];
            if (candidate == null || candidate.IsHidden() || !(candidate.IsAssigned() || candidate.IsReady() ||
                candidate.IsCompleted() || candidate.IsFailed())) continue;
            number++;
            if (candidate.Pointer == chapter.Pointer) return (number, chapter);
        }
        return (0, chapter);
    }

    private void AddTaskSites(List<MissionSite> sites, TaskInstance task)
    {
        if (!IsActiveRouteTask(task)) return;
        var link = new MissionLink(null, task.Pointer);
        string title = task.GetTitle();
        if (string.IsNullOrWhiteSpace(title)) return;
        if (task.taskType == TaskType.Passenger && task.passenger is { } passenger)
        {
            // Some scripted tasks store the exact destination on the passenger and only a search area on the task.
            var destination = passenger.destNode ?? passenger.GetDestinationNode() ?? task.GetDestinationNode();
            if (destination?.GetUID() is { Length: > 0 } destinationId)
            {
                string name = passenger.GetName();
                if (string.IsNullOrWhiteSpace(name)) name = task.GetFullName();
                sites.Add(new MissionSite(destinationId, link, link, title,
                    $"Deliver {name} to {MissionLocationName(destinationId)}"));
                return;
            }
        }
        bool searchArea = task.markerType == JournalMarkerType.Rnd || IsSearchArea(task.marker) || IsSearchArea(task.marker2);
        var found = new HashSet<string>();
        if (!searchArea)
        {
            AddSite(task.destNode?.GetUID(), task.taskType == TaskType.Passenger ? "Disembark" :
                task.IsTradeTask() ? "Deliver" : "Destination");
            var targets = task.targetNodes;
            for (int i = 0; targets != null && i < targets.Count; i++)
                AddSite(targets[i]?.GetUID(), "Objective");
        }
        AddSite(FixedMissionNode(task.marker), "Objective");
        AddSite(FixedMissionNode(task.marker2), "Objective");
        if (found.Count == 0)
            sites.Add(new MissionSite(null, link, link, title, searchArea ? "Search area" : null));

        void AddSite(string node, string detail)
        {
            if (!string.IsNullOrEmpty(node) && found.Add(node))
                sites.Add(new MissionSite(node, link, link, title, detail));
        }
    }

    private static bool IsVisibleObjective(Journal entry) =>
        entry != null && entry.IsObjective() && !entry.IsHidden() && (entry.IsAssigned() || entry.IsReady()) &&
        !IsClosedJournalBranch(entry);

    private static bool IsClosedJournalBranch(Journal entry)
    {
        // An optional objective can stay assigned after its enclosing chapter or mission has ended.
        for (int depth = 0; entry != null && depth < 32; depth++, entry = entry.parent)
            if (entry.IsHidden() || entry.IsCompleted() || entry.IsFailed()) return true;
        return false;
    }

    private static bool IsActiveRouteTask(TaskInstance task) =>
        task != null && task.status is (TaskStatus.Assigned or TaskStatus.PrepReady or TaskStatus.Ready) &&
        !IsActiveFactionMission(task);

    private static bool IsSearchArea(JournalMarker marker) =>
        marker != null && (marker.type == JournalMarkerType.Rnd || marker.range > 0);

    private static string FixedMissionNode(JournalMarker marker) => marker?.type == JournalMarkerType.Fix && !IsSearchArea(marker)
        ? marker.node?.GetUID() : null;

    private void AddMissionGroup(List<MissionsRow> rows, IEnumerable<MissionSite> sites, string location, long? movement,
        string heading = null)
    {
        int groupStart = rows.Count;
        foreach (var group in sites.GroupBy(site => (site.Mission, site.Chapter))
                     .OrderBy(group => group.First().Title, StringComparer.CurrentCultureIgnoreCase)
                     .ThenBy(group => group.Key.Chapter))
        {
            var ordered = group.OrderBy(site => site.Order)
                .ThenBy(site => site.Objective.JournalId, StringComparer.Ordinal).ToList();
            var first = ordered[0];
            var details = new List<string>();
            foreach (var site in ordered)
            {
                if (!string.IsNullOrWhiteSpace(site.ChapterContext))
                    foreach (string line in site.ChapterContext.Split('\n'))
                        if (!details.Contains(line)) details.Add(line);
                if (!string.IsNullOrWhiteSpace(site.Detail) && !details.Contains(site.Detail)) details.Add(site.Detail);
            }
            string title = first.Chapter > 0 ? $"{first.Title} · Ch{first.Chapter}" : first.Title;
            int? dueIn = null;
            if (missionDeadlines.Count > 0)
            {
                int due = missionDeadlines.Where(deadline =>
                    ordered.Any(site => deadline.Journal == site.JournalPointer || deadline.Journal == site.ChapterPointer ||
                        (deadline.Journal == deadline.RootJournal && deadline.RootJournal == site.Mission.Task)))
                    .Select(deadline => deadline.Due).DefaultIfEmpty().Min();
                if (due >= missionTimerDay && missionTimerDay > 0) dueIn = due - missionTimerDay;
            }
            int? waitDays = null;
            foreach (var site in ordered)
            {
                if (missionWaitDays.TryGetValue(site.JournalPointer, out int objectiveWait) &&
                    (!waitDays.HasValue || objectiveWait < waitDays.Value)) waitDays = objectiveWait;
            }
            rows.Add(new MissionsRow(location, movement, title, string.Join("\n", details), ordered.Last().Objective,
                dueIn, first.Mission.Task, waitDays));
        }
        if (rows.Count > groupStart)
            rows.Insert(groupStart, new MissionsRow(location, movement, heading, null, default));
    }

    private void RenderMissions(List<MissionsRow> rows)
    {
        if (displayedMissions != null && displayedMissions.SequenceEqual(rows)) return;
        bool fromTop = resetTradeScroll || displayedMissions == null || missionsRows.anchoredPosition.y <= 0;
        float scrollPosition = fromTop ? 1 : missionsScroll.verticalNormalizedPosition;
        deadlineButtons.Clear();
        ClearMarketRows(missionsRows);
        int offset = 0;
        foreach (var item in rows)
        {
            bool heading = item.Link == default;
            var row = heading ? Surface(missionsRows, "Mission location", new Color(.86f, .66f, .32f, .33f)) :
                OutlinedRow(missionsRows, "Mission objective");
            string title = heading && item.Title == null ? MissionLocationName(item.Location) : item.Title;
            if (heading && item.Movement is long mp) title += $" · {mp} MP";
            if (item.DueIn is int days)
            {
                var color = MissionDeadlineRules.Urgency(days) switch
                {
                    MissionDeadlineRules.DeadlineUrgency.Urgent => Red,
                    MissionDeadlineRules.DeadlineUrgency.Approaching => Amber,
                    _ => Green
                };
                title += $" · <color=#{ColorUtility.ToHtmlStringRGB(color)}>Due in {days}d</color>";
            }
            if (item.WaitDays is int wait)
            {
                var color = MissionWaitRules.IsNearCompletion(wait) ? Green : Amber;
                title += $" · <color=#{ColorUtility.ToHtmlStringRGB(color)}>Wait for {wait} {(wait == 1 ? "day" : "days")}</color>";
            }
            float actionSpace = 8;
            if (!heading)
            {
                var journal = Button(row, "Open Journal", () => OpenRouteMission(item.Link));
                actionSpace += FitActionButton(journal, "Open Journal", 17, 28, actionSpace);
                if (item.DueIn.HasValue)
                {
                    const string extendLabel = "Extend +30d";
                    actionSpace += 5;
                    var extend = Button(row, extendLabel, () => ConfirmMissionDeadlineExtension(item.DeadlineMission));
                    actionSpace += FitActionButton(extend, extendLabel, 17, 28, actionSpace);
                    deadlineButtons.Add(extend);
                }
                actionSpace += 8;
            }
            var label = Label(row, title, 17, heading ? Blue : Ink);
            Place(label.rectTransform, 0, 1, 1, 1, 12, -30, -actionSpace, 0);
            int height = heading ? 32 : 34;
            if (!heading)
            {
                int textOffset = 30;
                AddDescription(item.Detail, Ink);
                height = textOffset + 4;
                void AddDescription(string text, Color color)
                {
                    if (string.IsNullOrEmpty(text)) return;
                    var description = Label(row, text, 13, color);
                    description.enableWordWrapping = true;
                    float width = missionsRows.rect.width > 40 ? Mathf.Max(40, missionsRows.rect.width - actionSpace - 12) : 620;
                    int lineHeight = Mathf.Max(20,
                        Mathf.CeilToInt(description.GetPreferredValues(text, width, float.PositiveInfinity).y) + 2);
                    Place(description.rectTransform, 0, 1, 1, 1, 12, -textOffset - lineHeight, -actionSpace, -textOffset);
                    textOffset += lineHeight;
                }
            }
            Place(row, 0, 1, 1, 1, 0, -offset - height + 2, 0, -offset);
            offset += height;
        }
        missionsRows.sizeDelta = new Vector2(0, offset);
        if (fromTop) ScrollToTop(missionsScroll);
        else missionsScroll.verticalNormalizedPosition = scrollPosition;
        displayedMissions = rows;
    }

    private void OpenRouteMission(MissionLink link)
    {
        if (!quaestoriumOpen || tradeTab != TradeTab.Missions || TradeRefreshInProgress || NativeModalIsOpen(caravan)) return;
        try
        {
            if (link.JournalId != null)
            {
                var entry = Journal.FindByUID(link.JournalId);
                if (!IsVisibleObjective(entry)) return;
                var mission = entry.GetLevel1Journal();
                if (mission == null || mission.IsHidden()) mission = entry;
                RememberMissionsScroll();
                CloseTradePlanForNativeUi();
                caravan.OpenObjective(mission, true);
                pendingJournalSelection = new PendingJournalSelection
                {
                    Objective = entry,
                    Mission = mission,
                    Tab = BookType.Objective
                };
                return;
            }
            var tasks = caravan.taskHolder?.instances;
            for (int i = 0; tasks != null && i < tasks.Count; i++)
            {
                var task = tasks[i];
                if (!IsActiveRouteTask(task) || task.Pointer != link.Task) continue;
                RememberMissionsScroll();
                CloseTradePlanForNativeUi();
                caravan.OpenTask(task);
                pendingJournalSelection = new PendingJournalSelection { Task = task, Tab = BookType.Task };
                return;
            }
        }
        catch (Exception error)
        {
            ClearMissionsReturn();
            ReportInterfaceReadError("opening a mission in the Journal", error);
        }
    }

    private void RememberMissionsScroll()
    {
        string node = caravan.curNode?.GetUID();
        if (node == null) return;
        missionsScroll.StopMovement();
        missionsReturn = (node, caravan.InSettlement(), Mathf.Max(0, missionsScroll.content.anchoredPosition.y));
    }

    private bool CanReturnToMissions(string node, bool inSettlement) =>
        missionsReturn is { } saved && saved.Node == node && saved.InSettlement == inSettlement;

    private void ClearMissionsReturn()
    {
        missionsReturn = null;
        restoreMissionsScroll = false;
    }

    private void SettleMissionsScroll()
    {
        if (restoreMissionsScroll && missionsReturn is { } saved)
        {
            missionsScroll.StopMovement();
            float range = missionsScroll.content.rect.height - missionsScroll.viewport.rect.height;
            if (range > 0) missionsScroll.verticalNormalizedPosition = 1 - Mathf.Clamp01(saved.Offset / range);
            else ScrollToTop(missionsScroll);
        }
        else ScrollToTop(missionsScroll);
        restoreMissionsScroll = false;
    }

    private void FinishJournalSelection()
    {
        var pending = pendingJournalSelection;
        if (pending == null) return;
        if (Time.unscaledTime >= pending.Expires)
        {
            pendingJournalSelection = null;
            log.LogDebug($"QUAESTOR_JOURNAL selection unavailable in tab={pending.Tab}");
            return;
        }
        if (Time.frameCount < pending.NextFrame || !caravan.IsOpenBookUI(BookType.Any) ||
            caravan.bookUI is not { } book) return;

        try
        {
            // Opening the book can rebuild the list after the original click.
            if (book.bookType != pending.Tab)
            {
                if (!pending.TabRequested)
                {
                    pending.TabRequested = true;
                    pending.NextFrame = Time.frameCount + 1;
                    book.SetBookType(pending.Tab);
                }
                return;
            }
            var row = pending.Task != null ? book.FindBookEntry(pending.Task) :
                book.FindBookEntry(pending.Mission) ?? book.FindBookEntry(pending.Objective);
            if (row == null)
            {
                if (!pending.Expanded)
                {
                    pending.Expanded = true;
                    pending.NextFrame = Time.frameCount + 1;
                    book.CreateEntries(false, true);
                }
                return;
            }
            if (pending.Selected && book.currentBookEntry?.Pointer == row.Pointer)
            {
                pendingJournalSelection = null;
                return;
            }
            book.SelectEntry(row);
            book.ScrollToEntry(row);
            pending.Selected = true;
            pending.NextFrame = Time.frameCount + 1;
        }
        catch (Exception error)
        {
            pendingJournalSelection = null;
            ReportInterfaceReadError("selecting a mission in the Journal", error);
        }
    }
}
