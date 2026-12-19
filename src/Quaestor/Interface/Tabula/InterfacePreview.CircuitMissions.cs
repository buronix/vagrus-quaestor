using System;
using System.Collections.Generic;
using System.Linq;
using Contract = VagrusQuaestor.TradePlanner.Contract;
using CircuitInput = VagrusQuaestor.TradePlanner.CircuitInput;
using TradeRow = VagrusQuaestor.TradePlanner.TradeRow;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    /**
        <summary>Consumes a matching mission step from the current plan when native acceptance or delivery changed the observed state as predicted.</summary>
    */
    private bool TryAdvanceMission(CircuitInput current)
    {
        var previous = circuitInput;
        if (plannedMissionReceipt is not { } receipt || previous == null ||
            circuitRows is not { Count: > 0 } rows || rows[0] is not { StopIndex: 0 } first) return false;

        int consumed;
        int direction;
        Contract contract;
        if (receipt.Accepted)
        {
            if (first.Accept is not { } acceptance || acceptance.Instance != receipt.Instance ||
                previous.Contracts.Any(active => active.Instance == receipt.Instance)) return false;
            contract = current.Contracts.FirstOrDefault(active => active.Instance == receipt.Instance);
            var projected = rows.Where(row => row.TurnIn is { Projected: true } delivery &&
                delivery.Instance == receipt.Instance).ToArray();
            if (contract.Instance == IntPtr.Zero || contract.OtherRequirements || contract.MarketId != acceptance.Destination ||
                contract.FactionId != acceptance.FactionId || contract.Payment != acceptance.Reward ||
                contract.Deadline != (long)previous.Day + acceptance.Deadline ||
                !MatchesDelivery(projected, contract) || projected.Sum(row => (long)row.Total) != contract.Payment) return false;
            consumed = 1;
            direction = 1;
        }
        else
        {
            if (first.TurnIn is not { Pending: null, FirstRow: true, Projected: false } delivery ||
                delivery.Instance != receipt.Instance || current.Contracts.Any(active => active.Instance == receipt.Instance))
                return false;
            contract = previous.Contracts.FirstOrDefault(active => active.Instance == receipt.Instance);
            var completed = rows.TakeWhile(row => row.StopIndex == 0 && row.TurnIn?.Instance == receipt.Instance).ToArray();
            if (contract.Instance == IntPtr.Zero || !MatchesDelivery(completed, contract)) return false;
            consumed = completed.Length;
            direction = -1;
        }

        var changed = contract.Goods.ToDictionary(item => item.GoodsId);
        foreach (var (id, goods) in changed)
        {
            if (goods.StackSize <= 0) return false;
            var old = previous.Cargo.FirstOrDefault(lot => lot.GoodsId == id);
            var now = current.Cargo.FirstOrDefault(lot => lot.GoodsId == id);
            long delta = (long)direction * goods.Units;
            long mainAfter = old.MainUnits + delta;
            long packed = (mainAfter + goods.StackSize - 1) / goods.StackSize;
            long slots = receipt.Accepted ? Math.Max(old.OccupiedMainSlots, packed) : Math.Min(old.OccupiedMainSlots, packed);
            if (mainAfter < 0 ||
                now.MainUnits != mainAfter || now.Units != old.Units + delta ||
                now.OccupiedMainSlots != slots) return false;
        }

        var last = rows[consumed - 1];
        long adjustment = current.Cash - last.TotalCash;
        if (current.FreeSlots != last.FreeMainSlots || (receipt.Accepted && current.Cash != previous.Cash) ||
            rows.Skip(consumed).Any(row => row.TotalCash + adjustment < 0)) return false;
        var otherFactionOffers = current.Offers.Select(offer => offer.Instance).ToHashSet();
        bool IgnoreOffer(TradePlanner.MissionOffer offer) => receipt.Accepted &&
            (offer.Instance == receipt.Instance || (offer.FactionId == contract.FactionId &&
                !otherFactionOffers.Contains(offer.Instance) &&
                !rows.Skip(consumed).Any(row => row.Accept?.Instance == offer.Instance)));

        CircuitInput WithoutAction(CircuitInput input) => new(
            input.Cargo.Where(lot => !changed.ContainsKey(lot.GoodsId)).ToArray(), input.Stops,
            previous.FreeSlots, previous.Cash, input.Contracts.Where(active => active.Instance != receipt.Instance).ToArray(),
            input.Offers.Where(offer => !IgnoreOffer(offer)).ToArray(), input.Day, input.Provisions, input.MarketStockLifetime);
        if (!SameCircuitInput(WithoutAction(previous), WithoutAction(current), ignoreOfferEligibility: true)) return false;

        circuitRows = rows.Skip(consumed).Select(row =>
        {
            if (receipt.Accepted && row.TurnIn is { Projected: true } delivery && delivery.Instance == receipt.Instance)
                row = row with { TurnIn = delivery with { Projected = false, Deadline = contract.Deadline } };
            return row with { TotalCash = row.TotalCash + adjustment };
        }).ToList();
        return true;
    }

    private static bool MatchesDelivery(IReadOnlyCollection<TradeRow> rows, Contract contract) =>
        rows.Count > 0 && contract.Goods.Count > 0 &&
        rows.GroupBy(row => row.GoodsId).Select(group => (group.Key, Units: group.Sum(row => row.Units)))
            .OrderBy(item => item.Key, StringComparer.Ordinal).SequenceEqual(contract.Goods
                .Select(goods => (goods.GoodsId, goods.Units)).OrderBy(item => item.GoodsId, StringComparer.Ordinal));
}
