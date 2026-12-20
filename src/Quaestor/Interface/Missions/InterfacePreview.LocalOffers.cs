using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Vagrus;
using MissionCargo = VagrusQuaestor.TradePlanner.MissionCargo;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private RectTransform localOffers, localOfferRows;
    private ScrollRect localOfferScroll;
    private TMP_Text localOfferStatus, factionSlotStatus;
    private string localOfferMarket;
    private float localOfferLoadUntil;
    private bool requestedAvailable;
    private List<LocalOffer> displayedLocalOffers;

    private readonly record struct LocalOffer(IntPtr Instance, string FactionId, string FactionName, string Destination, int Stop,
        int Reward, int Reputation, bool CanAccept, MissionCargo[] Goods, int Deadline, int? RouteDays, bool Accepted = false,
        bool CanDeliver = false);

    private void BuildLocalOffers(RectTransform window)
    {
        localOffers = Rect("Faction Missions", window);
        Place(localOffers, 0, 0, 1, 1, 16, 16, -16, -91);
        localOfferStatus = Label(localOffers, "", 15, Blue);
        Place(localOfferStatus.rectTransform, 0, 1, .54f, 1, 16, -30, -8, 0);
        factionSlotStatus = Label(localOffers, "", 15, Ink);
        Place(factionSlotStatus.rectTransform, .54f, 1, 1, 1, 8, -30, -218, 0);
        BuildTradeOfferRefresh();
        var headers = OutlinedRow(localOffers, "Offer columns");
        Place(headers, 0, 1, 1, 1, 16, -63, -29, -34);
        Place(Label(headers, "Faction and rewards", 15, Muted, TextAnchor.MiddleCenter).rectTransform, 0, 0, .50f, 1);
        Place(Label(headers, "Required cargo", 15, Muted, TextAnchor.MiddleCenter).rectTransform, .50f, 0, .72f, 1);
        Place(Label(headers, "Deadline / Cursus", 15, Muted, TextAnchor.MiddleCenter).rectTransform, .72f, 0, .87f, 1);
        localOfferRows = Scroll(localOffers, 67, 16, 0, out localOfferScroll);
        SetVisible(localOffers, false);
    }

    private void ShowLocalOffers()
    {
        string market = CurrentActionMarket();
        if (market != null && !CanActAt(market)) return;
        pendingMissionAction = null;
        localOfferMarket = market;
        localOfferLoadUntil = Time.unscaledTime + 3;
        requestedAvailable = false;
        localOfferStatus.text = market == null ? "Accepted contracts" : "Loading local faction offers…";
        SetVisible(localOffers, true);
        ClearOfferRows();
        resetTradeScroll = true;
        try
        {
            // Keep Quaestorium visible while the game prepares its settlement board underneath.
            if (market != null && !BaseUIEx.IsOpenFactionUI) caravan.OpenCaravanUI(true, MenuType.Faction);
            RefreshLocalOfferBoard();
            RefreshLocalOffers();
        }
        catch (Exception error) { ReportOfferReadError(error); }
    }

    private void CloseLocalOffers()
    {
        localOfferMarket = null;
        if (localOffers != null) SetVisible(localOffers, false);
    }

    private void RefreshLocalOfferBoard()
    {
        if (localOfferMarket == null)
        {
            if (tradeTab == TradeTab.FactionMissions && CurrentActionMarket() != null) ShowLocalOffers();
            return;
        }
        if (CurrentActionMarket() != localOfferMarket)
        {
            localOfferMarket = null;
            if (tradeTab == TradeTab.FactionMissions && CurrentActionMarket() != null) ShowLocalOffers();
            return;
        }
        // Delivery actions temporarily own the native Active board.
        if (deliveryBatchMarket != null || pendingMissionAction?.Category == FactionCategory.Active ||
            (dispatchedAcceptance != null && dispatchedMissionCategory == FactionCategory.Active)) return;
        if (HasFactionBoard(FactionCategory.Available)) return;
        if (Time.unscaledTime >= localOfferLoadUntil)
        {
            return;
        }
        try
        {
            if (requestedAvailable || !BaseUIEx.IsOpenFactionUI || BaseUIEx.FactionUI == null) return;
            requestedAvailable = true;
            BaseUIEx.FactionUI.ButtonAvailable(true);
        }
        catch (Exception error) { ReportOfferReadError(error); }
    }

    private void ReportOfferReadError(Exception error)
    {
        ClearOfferRows();
        localOfferLoadUntil = 0;
        localOfferStatus.text = "The local faction board is unavailable.";
        ReportInterfaceReadError("reading local trade offers", error);
    }

    private static bool IsEligibleLocalOffer(TaskInstance task, string market) =>
        task.status == TaskStatus.Generated && task.IsTradeTask() && task.sourceNode?.GetUID() == market &&
        task.faction != null && task.faction.GetTier() >= task.level;

    /**
        <summary>Reads transport offers and accepted deliveries, then groups them by itinerary order and estimated arrival.</summary>
    */
    private void RefreshLocalOffers(IReadOnlyDictionary<string, int?> routeDays = null, CargoSpace? space = null)
    {
        if (tradeTab != TradeTab.FactionMissions) return;
        try
        {
            routeDays ??= ReadMissionRouteTimes();
            var routeOrder = new Dictionary<string, int>();
            foreach (int i in route.UpcomingStopIndices(routeLoop))
                routeOrder.TryAdd(route[i], routeOrder.Count);
            var capacity = space ?? ReadCargoSpace();
            factionSlotStatus.text = FormatCargoSpace(capacity);
            var partialRoom = capacity.PartialRoom;
            int? freeSlots = capacity.Free;
            var offers = new List<LocalOffer>();
            var factions = new Dictionary<string, Faction>();
            var board = localOfferMarket != null && HasFactionBoard(FactionCategory.Available) ? BaseUIEx.FactionUI : null;
            RefreshTradeOfferButton(board);
            var tasks = board?.FactionData;
            for (int i = 0; tasks != null && i < tasks.Count; i++)
            {
                var row = tasks[i]?.TryCast<TaskRowData>();
                var task = row?.taskInstance;
                if (task == null || !IsEligibleLocalOffer(task, localOfferMarket)) continue;
                var faction = task.faction;
                string factionId = faction.GetUID();
                if (string.IsNullOrEmpty(factionId)) continue;
                factions.TryAdd(factionId, faction);
                string destination = task.destNode?.GetUID();
                int stop = destination != null && routeOrder.TryGetValue(destination, out int order) ? order : int.MaxValue;
                // Generated offers already store the advertised bonus. The expected getter returned zero before acceptance.
                offers.Add(new LocalOffer(task.Pointer, factionId, faction.GetName(), destination, stop, task.payment,
                    task.factionReputation, board.CanTake(task),
                    ReadOfferGoods(task, partialRoom, freeSlots),
                    task.expireDays > 0 ? task.expireDays : -1, GetMissionRouteDays(destination, routeDays)));
            }
            ReadAcceptedMissions(offers, factions, routeOrder, routeDays, capacity);
            offers = offers.OrderBy(offer => offer.Destination == localOfferMarket && localOfferMarket != null ? -1 : offer.Stop)
                .ThenBy(offer => OfferDestination(offer), StringComparer.OrdinalIgnoreCase)
                .ThenBy(offer => offer.Destination, StringComparer.Ordinal)
                .ThenByDescending(offer => offer.Accepted)
                .ThenBy(offer => offer.FactionName, StringComparer.OrdinalIgnoreCase).ToList();
            localOfferStatus.text = localOfferMarket == null ? "Accepted contracts" : board == null
                ? Time.unscaledTime < localOfferLoadUntil ? "Loading local faction offers…" : "The local faction board is unavailable."
                : offers.Count == 0 ? "No local trade offers at your faction tiers." :
                freeSlots.HasValue ? "Offers listed in Cursus order · Red indicates insufficient main cargo space" :
                "Offers listed in Cursus order · Main cargo space unavailable";
            if (displayedLocalOffers != null && displayedLocalOffers.Count == offers.Count &&
                displayedLocalOffers.Zip(offers, (previous, current) =>
                    (previous with { Goods = current.Goods }) == current && previous.Goods.SequenceEqual(current.Goods)).All(equal => equal))
                return;
            RenderLocalOffers(offers, factions, localOfferMarket);
        }
        catch (Exception error) { ReportOfferReadError(error); }
    }

    private void ReadAcceptedMissions(List<LocalOffer> offers, Dictionary<string, Faction> factions,
        Dictionary<string, int> routeOrder, IReadOnlyDictionary<string, int?> routeDays, CargoSpace space)
    {
        var tasks = caravan.taskHolder?.instances;
        int day = Calendar.Instance?.DayStamp ?? -1;
        string local = CurrentActionMarket();
        var inventory = local == null ? null : ReadDeliveryInventory(space);
        for (int i = 0; tasks != null && i < tasks.Count; i++)
        {
            var task = tasks[i];
            if (!IsActiveFactionMission(task)) continue;
            var faction = task.faction;
            string id = faction.GetUID();
            if (string.IsNullOrEmpty(id)) continue;
            factions.TryAdd(id, faction);
            string destination = task.destNode?.GetUID();
            int stop = destination != null && routeOrder.TryGetValue(destination, out int order) ? order : int.MaxValue;
            int expires = task.GetExpireDaysStamp();
            bool localDelivery = local != null && destination == local;
            bool canDeliver = false;
            if (localDelivery)
            {
                try { canDeliver = ReadLocalDelivery(task, local, inventory).HasValue; }
                catch (Exception error) { ReportInterfaceReadError("checking a local delivery", error); }
            }
            offers.Add(new LocalOffer(task.Pointer, id, faction.GetName(), destination, stop, task.payment,
                task.factionReputation, false, ReadOfferGoods(task, null, null),
                expires > 0 && day > 0 ? Math.Max(0, expires - day) : -1,
                localDelivery ? 0 : GetMissionRouteDays(destination, routeDays), Accepted: true, CanDeliver: canDeliver));
        }
    }

    private readonly record struct CargoSpace(int? Free, int? Occupied, Dictionary<string, int> PartialRoom,
        Dictionary<string, int> OccupiedByGoods, Dictionary<string, int> MainUnits);

    /**
        <summary>Reads the main cargo slot occupancy and the remaining room in partial stacks.</summary>
    */
    private CargoSpace ReadCargoSpace()
    {
        var partialRoom = new Dictionary<string, int>();
        var occupiedByGoods = new Dictionary<string, int>();
        var mainUnits = new Dictionary<string, int>();
        var cargo = caravan.cargo;
        var slots = cargo != null && !cargo._viewModelDirty && !cargo._viewModelNeedsRebuild ? cargo._slotViewModels : null;
        if (slots == null || slots.Count == 0) return new CargoSpace(null, null, partialRoom, occupiedByGoods, mainUnits);
        int free = 0;
        int occupied = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            const CargoSlotType availableMain = CargoSlotType.Main | CargoSlotType.Available;
            if (slot == null || (slot.Type & availableMain) != availableMain || slot.IsStashSlot()) continue;
            if (slot.IsEmpty)
            {
                free++;
                continue;
            }
            occupied++;
            var goods = slot.Goods;
            string id = goods?.GetID();
            if (string.IsNullOrEmpty(id) || slot.Quantity <= 0) continue;
            partialRoom.TryGetValue(id, out int previous);
            partialRoom[id] = previous + Math.Max(0, goods.qtyPerSlot - slot.Quantity);
            occupiedByGoods.TryGetValue(id, out int used);
            occupiedByGoods[id] = used + 1;
            mainUnits.TryGetValue(id, out int units);
            mainUnits[id] = units + slot.Quantity;
        }
        return new CargoSpace(free, occupied, partialRoom, occupiedByGoods, mainUnits);
    }

    private static string FormatCargoSpace(CargoSpace space) =>
        $"Free main slots: {space.Free?.ToString() ?? "—"}  ·  Occupied main slots: {space.Occupied?.ToString() ?? "—"}";

    /**
        <summary>Calculates the additional cargo slots required by the offer after considering compatible partial stacks.</summary>
    */
    private static MissionCargo[] ReadOfferGoods(TaskInstance task, Dictionary<string, int> partialRoom, int? freeSlots)
    {
        var goods = new Dictionary<string, MissionCargo>();
        var requirements = task.goodsList;
        for (int i = 0; requirements != null && i < requirements.Count; i++)
        {
            var line = requirements[i];
            string id = line?.goods?.GetID();
            if (string.IsNullOrEmpty(id) || line.qty <= 0) continue;
            goods.TryGetValue(id, out var previous);
            goods[id] = new MissionCargo(id, line.goods.GetName(), checked(previous.Units + line.qty),
                line.goods.qtyPerSlot, false);
        }
        int slotsLeft = freeSlots ?? 0;
        var result = new List<MissionCargo>();
        foreach (var item in goods.Values)
        {
            int room = 0;
            partialRoom?.TryGetValue(item.GoodsId, out room);
            int remaining = Math.Max(0, item.Units - room);
            int slots = item.StackSize > 0 ? (int)((remaining + (long)item.StackSize - 1) / item.StackSize) : 0;
            result.Add(item with { ShortOnSpace = freeSlots.HasValue && slots > slotsLeft });
            slotsLeft = Math.Max(0, slotsLeft - slots);
        }
        return result.ToArray();
    }

    private void ClearOfferRows()
    {
        displayedLocalOffers = null;
        localOfferRows.sizeDelta = Vector2.zero;
        for (int i = localOfferRows.childCount - 1; i >= 0; i--)
        {
            var child = localOfferRows.GetChild(i).gameObject;
            child.SetActive(false);
            UnityEngine.Object.Destroy(child);
        }
    }

    private string OfferDestination(LocalOffer offer) =>
        offer.Destination == null ? "Unknown destination" : SettlementName(offer.Destination);

    private void RenderLocalOffers(List<LocalOffer> offers, Dictionary<string, Faction> factions, string market)
    {
        bool fromTop = resetTradeScroll || displayedLocalOffers == null || localOfferRows.anchoredPosition.y <= 0;
        float scroll = fromTop ? 1 : localOfferScroll.verticalNormalizedPosition;
        ClearOfferRows();
        displayedLocalOffers = offers;
        int offset = 0;
        foreach (var group in offers.GroupBy(offer => offer.Destination))
        {
            var first = group.First();
            bool localDeliveries = market != null && first.Destination == market && group.Any(offer => offer.Accepted);
            string suffix = first.Stop == int.MaxValue && !localDeliveries ? " · Off route" : "";
            var heading = Surface(localOfferRows, "Offer destination", CurrentStopTint, false);
            Place(heading, 0, 1, 1, 1, 0, -offset - 30, 0, -offset);
            float headingRightInset = 0;
            if (localDeliveries)
            {
                var deliverAll = Button(heading, "Turn In all",
                    group.Any(offer => offer.CanDeliver) ? () => DeliverAllFactionMissions(market) : null);
                headingRightInset = FitActionButton(deliverAll, "Turn In all", 15, 26, 8) + 16;
            }
            Place(Label(heading, OfferDestination(first) + suffix, 18, Blue).rectTransform,
                0, 0, 1, 1, 12, 0, -headingRightInset, 0);
            offset += 32;
            foreach (var offer in group)
            {
                int height = MissionRowHeight(offer.Goods.Length);
                var row = OutlinedRow(localOfferRows, "Local offer");
                Place(row, 0, 1, 1, 1, 0, -offset - height + 2, 0, -offset);
                RenderLocalOffer(row, offer, factions[offer.FactionId], market);
                offset += height;
            }
        }
        localOfferRows.sizeDelta = new Vector2(0, offset);
        if (fromTop) ScrollToTop(localOfferScroll);
        else localOfferScroll.verticalNormalizedPosition = scroll;
    }

    private void RenderLocalOffer(RectTransform row, LocalOffer offer, Faction faction, string market)
    {
        var emblemArea = Rect("Faction emblem position", row);
        Place(emblemArea, 0, .5f, 0, .5f, 12, -12, 36, 12);
        var factionIcon = Rect("Faction emblem", emblemArea).gameObject.AddComponent<RawImage>();
        factionIcon.raycastTarget = false;
        factionIcon.enabled = false;
        LoadFactionIcon(faction, factionIcon);
        Place(Label(row, offer.FactionName, 17, Ink).rectTransform, 0, 0, .30f, 1, 43, 0, -6);
        string reward = caravan.FormatMoney(offer.Reward, true, true, 3);
        Place(Label(row, reward, 15, Green).rectTransform, .30f, 0, .42f, 1);
        var ribbon = Rect("Reputation ribbon", row);
        Place(ribbon, .42f, .5f, .42f, .5f, 0, -7, 12, 7);
        Place(Surface(ribbon, "Ribbon top", Amber, false), 0, .8f, 1, 1);
        Place(Surface(ribbon, "Ribbon body", Amber, false), .12f, .35f, .88f, .70f);
        var tip = Surface(ribbon, "Ribbon tip", Amber, false);
        Place(tip, .22f, .2f, .78f, .58f);
        tip.localEulerAngles = new Vector3(0, 0, 45);
        Place(Label(row, offer.Reputation.ToString("+0;-0;0"), 15, Ink).rectTransform, .42f, 0, .49f, 1, 17);

        DrawMissionCargo(row, .50f, .72f, offer.Goods);
        Color deadlineColor = !offer.RouteDays.HasValue || offer.Deadline <= 0 ? Muted :
            offer.RouteDays > offer.Deadline ? Red : TradePlanner.HasTightDeadline(offer.Deadline, offer.RouteDays) ? Amber : Ink;
        var timing = Label(row, FormatMissionTiming(offer.Deadline, offer.RouteDays, offer.Stop != int.MaxValue),
            15, deadlineColor, TextAnchor.MiddleCenter);
        timing.enableAutoSizing = true;
        timing.fontSizeMin = 11;
        timing.fontSizeMax = 15;
        Place(timing.rectTransform, .72f, 0, .87f, 1);
        if (offer.Accepted)
        {
            if (market != null && offer.Destination == market)
            {
                var deliver = Button(row, "Turn In contract",
                    offer.CanDeliver ? () => DeliverFactionMission(market, offer.Instance) : null);
                FitActionButton(deliver, "Turn In", 15, 32, 8);
            }
            else Place(Label(row, "Accepted", 15, Blue, TextAnchor.MiddleCenter).rectTransform, .87f, 0, 1, 1);
            return;
        }
        var accept = Button(row, "Accept contract", offer.CanAccept ? () => AcceptLocalOffer(market, offer.Instance) : null);
        Place(accept, .87f, .5f, 1, .5f, 0, -16, -8, 16);
        LabelMissionAccept(accept, offer.Deadline, offer.RouteDays);
    }

    private void AcceptLocalOffer(string market, IntPtr instance)
    {
        if (TradeRefreshInProgress) return;
        try
        {
            if (!DispatchTaskRow(market, instance, FactionCategory.Available))
                RefreshLocalOffers();
        }
        catch (Exception error) { ReportInterfaceReadError("opening a local contract offer", error); }
    }
}
