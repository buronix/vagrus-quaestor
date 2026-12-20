using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BepInEx;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private readonly bool traceMissionsSnapshot;
    private string lastMissionsSnapshot;

    /**
        <summary>Writes the active Journal objectives and resolved destinations to an optional managed diagnostic snapshot.</summary>
    */
    private void SaveMissionsSnapshot(Dictionary<IntPtr, (string Id, Journal Entry)> journals,
        IReadOnlyList<MissionSite> sites)
    {
        try
        {
            var entries = new Dictionary<IntPtr, MissionTraceEntry>();
            foreach (var (_, entry) in journals.Values)
            {
                try
                {
                    if (!entry.IsObjective() || !(entry.IsAssigned() || entry.IsReady()) || HasHiddenAncestor(entry))
                        continue;
                    // Capture active candidates and their visible ancestors, including branches rejected by the current view.
                    var current = entry;
                    for (int depth = 0; depth < 32 && current != null; depth++, current = current.parent)
                    {
                        if (current.IsHidden() || entries.ContainsKey(current.Pointer)) break;
                        var marker = current.marker;
                        var regions = current.GetRegions();
                        var regionIds = new List<string>();
                        var configuredRegions = new List<string>();
                        for (int i = 0; regions != null && i < regions.Count; i++)
                            if (regions[i]?.GetUID() is { Length: > 0 } id) regionIds.Add(id);
                        var regionUids = current.regionuids;
                        for (int i = 0; regionUids != null && i < regionUids.Count; i++)
                            if (!string.IsNullOrEmpty(regionUids[i])) configuredRegions.Add(regionUids[i]);
                        entries.Add(current.Pointer, new MissionTraceEntry(JournalId(current), JournalId(current.parent),
                            current.GetLevel(), current.order, current.Objective.ToString(), current.IsOptional(),
                            current.GetTitle(), current.GetDescription(), configuredRegions, regionIds, current.markeruid,
                            current.markerType.ToString(), marker?.type.ToString(), marker?.range,
                            marker?.node?.GetUID(), FixedMissionNode(marker)));
                    }
                }
                catch (Exception error) { ReportInterfaceReadError("capturing a mission objective", error); }
            }

            var snapshot = new
            {
                Schema = 1,
                Day = Calendar.Instance?.DayStamp,
                Node = caravan.curNode?.GetUID(),
                Cursus = route.UpcomingStopIndices(routeLoop).Select(i => route[i]).ToArray(),
                Entries = entries.Values.OrderBy(entry => entry.Id, StringComparer.Ordinal).ToArray(),
                PointsOfInterest = missionPointsOfInterest.OrderBy(place => place.Key, StringComparer.Ordinal)
                    .Select(place => new { Id = place.Key, Name = place.Value }).ToArray(),
                Places = sites.OrderBy(site => site.Objective.JournalId, StringComparer.Ordinal)
                    .ThenBy(site => site.Location, StringComparer.Ordinal).ThenBy(site => site.Region, StringComparer.Ordinal)
                    .Select(site => new { Id = site.Objective.JournalId, Market = site.Location, site.Location,
                        PointOfInterest = site.Location != null && missionPointsOfInterest.ContainsKey(site.Location),
                        site.Region, site.Chapter, site.Detail }).ToArray()
            };
            string json = JsonSerializer.Serialize(snapshot);
            string directory = Path.Combine(Paths.BepInExRootPath, "quaestor");
            string file = Path.Combine(directory, "missions-last.json");
            if (json == lastMissionsSnapshot && File.Exists(file)) return;
            Directory.CreateDirectory(directory);
            string temporary = file + ".tmp";
            File.WriteAllText(temporary, json);
            File.Move(temporary, file, overwrite: true);
            lastMissionsSnapshot = json;
        }
        catch (Exception error) { ReportInterfaceReadError("saving the Missions snapshot", error); }

        string JournalId(Journal entry) => entry == null ? null : journals.GetValueOrDefault(entry.Pointer).Id;
    }

    private static bool HasHiddenAncestor(Journal entry)
    {
        for (int depth = 0; entry != null && depth < 32; depth++, entry = entry.parent)
            if (entry.IsHidden()) return true;
        return false;
    }

    private readonly record struct MissionTraceEntry(string Id, string Parent, int Level, int Order, string Status, bool Optional,
        string Title, string Description, IReadOnlyList<string> ConfiguredRegions, IReadOnlyList<string> Regions,
        string ConfiguredMarker, string ConfiguredMarkerType, string MarkerType, int? MarkerRange, string MarkerNode, string ExactNode);
}
