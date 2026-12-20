using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private string deliveryBatchMarket;
    private readonly HashSet<IntPtr> skippedBatchDeliveries = new();

    /**
        <summary>Reads actual carried goods, using the same non-stash cargo quantities as Tabula.</summary>
    */
    private Dictionary<string, int> ReadDeliveryInventory(CargoSpace space) =>
        ReadCaravanCargo(space, out _).ToDictionary(lot => "goods:" + lot.GoodsId, lot => lot.Units);

    /**
        <summary>Checks native eligibility and collects all goods and item requirements for a local contract.</summary>
    */
    private FactionDeliverySelection.Delivery? ReadLocalDelivery(TaskInstance task, string market,
        Dictionary<string, int> inventory)
    {
        if (market == null || !IsActiveFactionMission(task) || task.destNode?.GetUID() != market ||
            !task.CanTurnIn()) return null;

        var requirements = new Dictionary<string, int>();
        var goodsList = task.goodsList;
        for (int i = 0; goodsList != null && i < goodsList.Count; i++)
        {
            var line = goodsList[i];
            if (line == null || line.qty <= 0) continue;
            string id = line.goods?.GetID();
            if (string.IsNullOrEmpty(id)) return null;
            AddRequirement("goods:" + id, line.qty);
        }
        var items = task.itemList;
        for (int i = 0; items != null && i < items.Count; i++)
        {
            var line = items[i];
            if (line == null || line.qty <= 0) continue;
            string id = line.item?.GetID();
            if (string.IsNullOrEmpty(id) || caravan.itemHolder == null) return null;
            string key = "item:" + id;
            inventory.TryAdd(key, caravan.itemHolder.GetCount(line.item));
            AddRequirement(key, line.qty);
        }
        if (requirements.Any(requirement => !inventory.TryGetValue(requirement.Key, out int units) ||
                units < requirement.Value)) return null;
        return new FactionDeliverySelection.Delivery(task.Pointer, task.factionReputation, task.payment,
            task.GetExpireDaysStamp(), requirements);

        void AddRequirement(string key, int units)
        {
            requirements.TryGetValue(key, out int previous);
            requirements[key] = checked(previous + units);
        }
    }

    private bool CanDeliverFactionMission(string market, IntPtr instance)
    {
        var tasks = caravan.taskHolder?.instances;
        for (int i = 0; tasks != null && i < tasks.Count; i++)
        {
            var task = tasks[i];
            if (task != null && task.Pointer == instance)
                return ReadLocalDelivery(task, market, ReadDeliveryInventory(ReadCargoSpace())).HasValue;
        }
        return false;
    }

    private void DeliverFactionMission(string market, IntPtr instance)
    {
        if (tradeTab != TradeTab.FactionMissions || !CanActAt(market) || TradeRefreshInProgress) return;
        try
        {
            if (CanDeliverFactionMission(market, instance))
                QueueMissionAction(market, instance, FactionCategory.Active);
        }
        catch (Exception error)
        {
            pendingMissionAction = null;
            RestoreFactionOfferBoard();
            ReportInterfaceReadError("starting a faction delivery", error);
        }
    }

    /**
        <summary>Starts a user-authorized batch of local deliveries, rechecking inventory after each native completion.</summary>
    */
    private void DeliverAllFactionMissions(string market)
    {
        if (tradeTab != TradeTab.FactionMissions || !CanActAt(market) || TradeRefreshInProgress) return;
        deliveryBatchMarket = market;
        skippedBatchDeliveries.Clear();
        QueueNextFactionDelivery();
    }

    private void QueueNextFactionDelivery()
    {
        string market = deliveryBatchMarket;
        if (tradeTab != TradeTab.FactionMissions || !CanActAt(market))
        {
            EndFactionDeliveryBatch();
            return;
        }
        try
        {
            var inventory = ReadDeliveryInventory(ReadCargoSpace());
            var deliveries = new List<FactionDeliverySelection.Delivery>();
            var tasks = caravan.taskHolder?.instances;
            for (int i = 0; tasks != null && i < tasks.Count; i++)
            {
                var task = tasks[i];
                if (task == null || skippedBatchDeliveries.Contains(task.Pointer)) continue;
                try
                {
                    if (ReadLocalDelivery(task, market, inventory) is { } delivery) deliveries.Add(delivery);
                }
                catch (Exception error) { ReportInterfaceReadError("checking a batch delivery", error); }
            }
            var selected = FactionDeliverySelection.Select(deliveries, inventory);
            if (selected.Count == 0)
            {
                EndFactionDeliveryBatch();
                return;
            }
            QueueMissionAction(market, selected[0].Instance, FactionCategory.Active);
        }
        catch (Exception error)
        {
            pendingMissionAction = null;
            EndFactionDeliveryBatch();
            ReportInterfaceReadError("selecting faction deliveries", error);
        }
    }

    private void FactionDeliveryUnavailable(IntPtr instance)
    {
        if (deliveryBatchMarket != null)
        {
            skippedBatchDeliveries.Add(instance);
            QueueNextFactionDelivery();
        }
        else RestoreFactionOfferBoard();
    }

    private void EndFactionDeliveryBatch()
    {
        deliveryBatchMarket = null;
        skippedBatchDeliveries.Clear();
        RestoreFactionOfferBoard();
    }

    private void RestoreFactionOfferBoard()
    {
        if (tradeTab != TradeTab.FactionMissions || !quaestoriumOpen) return;
        localOfferLoadUntil = Time.unscaledTime + 3;
        requestedAvailable = false;
        displayedLocalOffers = null;
        nextTradeRefresh = 0;
    }
}
