using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    /**
        <summary>Copies eligible faction offers and contract requirements into the managed planner input.</summary>
    */
    private List<TradePlanner.MissionOffer> ReadCircuitOffers(Dictionary<string, Faction> factions,
        IReadOnlyDictionary<string, int?> routeDays, CargoSpace space)
    {
        var offers = new List<TradePlanner.MissionOffer>();
        string market = CurrentActionMarket();
        if (market == null || routeDays == null || !space.Free.HasValue) return offers;
        try
        {
            var tasks = caravan.curNode.taskInstances;
            if (tasks == null) return offers;
            var room = space.PartialRoom;
            int? freeSlots = space.Free;
            for (int i = 0; i < tasks.Count; i++)
            {
                var task = tasks[i];
                if (task == null || !IsEligibleLocalOffer(task, market) ||
                    task.tradeTask?.type is not (TradeTaskType.DistributionRun or TradeTaskType.ProcurementJob or
                        TradeTaskType.SupplyRun or TradeTaskType.RestockErrand) ||
                    task.payment <= 0 || task.expireDays <= 0 || (task.itemList?.Count ?? 0) > 0) continue;
                // All four observed trade contract types supplied their cargo without a same-frame debit.
                string destination = task.destNode?.GetUID();
                int? arrival = GetMissionRouteDays(destination, routeDays);
                if (destination == market || !arrival.HasValue || arrival.Value > task.expireDays) continue;
                var faction = task.faction;
                string factionId = faction.GetUID();
                if (string.IsNullOrEmpty(factionId) || task.HasConflictingTask() ||
                    caravan.taskHolder.CountActiveFactionTasks(faction) >= TaskTweak.MaxActiveTasksForFaction(faction)) continue;
                var cargo = ReadOfferGoods(task, room, freeSlots);
                if (cargo.Length == 0 || cargo.Any(item => item.StackSize <= 0)) continue;
                bool canTake = task.CanTake();
                if (!canTake && !cargo.Any(item => item.ShortOnSpace)) continue;
                factions.TryAdd(factionId, faction);
                offers.Add(new TradePlanner.MissionOffer(task.Pointer, factionId, faction.GetName(), destination,
                    task.payment, cargo, canTake, task.expireDays, arrival.Value, task.factionReputation));
            }
        }
        catch (Exception error)
        {
            ReportInterfaceReadError("planning local faction missions", error);
            offers.Clear();
        }
        return offers;
    }

    /**
        <summary>Shows a selected contract's reward, reputation, timing and native acceptance action.</summary>
    */
    private void RenderMissionRow(RectTransform row, TradePlanner.TradeRow step, TradePlanner.MissionAcceptance mission,
        Dictionary<string, Faction> factions, int materialsPerLine)
    {
        if (factions.TryGetValue(mission.FactionId, out var faction))
        {
            var emblem = Rect("Faction mission emblem", row);
            Place(emblem, 0, .5f, 0, .5f, 7, -12, 31, 12);
            var icon = Rect("Faction artwork", emblem).gameObject.AddComponent<UnityEngine.UI.RawImage>();
            icon.enabled = false;
            icon.raycastTarget = false;
            LoadFactionIcon(faction, icon);
        }
        Cell(row, 0, mission.FactionName, Ink, 16, 40);
        var accept = Button(row, "Accept faction mission",
            mission.Pending == null ? () => BeginMissionAcceptance(step.MarketId, mission.Instance) : null);
        Place(accept, Columns[1], .45f, Columns[2], 1, 6, 0, -8, -4);
        LabelMissionAccept(accept, mission.Deadline, mission.RouteDays);
        Cell(row, 1, mission.Pending ?? "Faction mission", Muted, 13, bottomHalf: true);
        string reputation = mission.Reputation == 0 ? "" : $" · Rep {mission.Reputation:+0;-0}";
        Cell(row, 2, "On delivery" + reputation, Muted, 13, topHalf: true);
        Cell(row, 2, caravan.FormatMoney(mission.Reward, true, true, 3), Green, 14, bottomHalf: true);
        Cell(row, 3, FormatProjectedCash(step.TotalCash), Ink, 15);
        Cell(row, 4, SettlementName(step.MarketId), Blue, 15, topHalf: true);
        string destination = $"<color=#{ColorUtility.ToHtmlStringRGB(Ink)}><b>{SettlementName(mission.Destination)}</b></color>";
        Cell(row, 4, $"To {destination} · {FormatMissionTiming(mission.Deadline, mission.RouteDays, true)}",
            TradePlanner.HasTightDeadline(mission.Deadline, mission.RouteDays) ? Amber : Muted, 12, bottomHalf: true);
        DrawMissionCargo(row, Columns[5], Columns[6], mission.Cargo, materialsPerLine);
        FreeSlotsCell(row, step.FreeMainSlots);
    }

    private string FormatProjectedCash(long cash) => cash < int.MaxValue
        ? caravan.FormatMoney((int)cash, true, true, 3) : cash.ToString(CultureInfo.InvariantCulture);
}
