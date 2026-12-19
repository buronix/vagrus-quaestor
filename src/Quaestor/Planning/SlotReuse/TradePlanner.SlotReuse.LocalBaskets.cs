using System.Collections.Generic;
using System.Linq;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    private static partial class SlotReuseSearch
    {
        private const int LocalBasketsPerCapacity = 8;
        private const int LocalBasketLimit = 256;

        // Evaluate the current stop before narrowing to the normal circuit width.
        // Keep distinct physical capacity and accepted offers while the basket is still incomplete.
        /**
            <summary>Retains local purchase combinations that differ in available cargo space or mission commitments.</summary>
        */
        private static List<CircuitState> KeepLocalBaskets(List<CircuitState> candidates, Dictionary<string, SaleOutlet[]> remainingPrices)
        {
            if (candidates.Count <= LocalBasketsPerCapacity) return candidates;

            var ordered = candidates.OrderByDescending(candidate => PotentialCash(candidate, remainingPrices)).ToArray();
            var groups = ordered.GroupBy(state => (state.FreeSlots, Missions: MissionCommitments(state))).ToArray();
            var selected = groups.Select(group => group.First()).Take(LocalBasketLimit).ToList();
            if (selected.Count == LocalBasketLimit) return selected;

            var alternatives = new HashSet<CircuitState>();
            foreach (var group in groups)
                alternatives.UnionWith(group.Skip(1).Take(LocalBasketsPerCapacity - 1));
            selected.AddRange(ordered.Where(alternatives.Contains).Take(LocalBasketLimit - selected.Count));
            return selected;
        }

        /**
            <summary>Keeps distinct feasible departure outcomes for continuation through the route.</summary>
        */
        private static List<CircuitState> KeepCompletedDepartures(List<CircuitState> candidates,
            Dictionary<string, SaleOutlet[]> remainingPrices, IReadOnlyList<int> buyingStops, IReadOnlyList<PurchaseProbe> laterProbes,
            IReadOnlyList<TradeRow> laterMandatory)
        {
            var ranked = KeepBest(candidates, remainingPrices, buyingStops, laterProbes, laterMandatory);
            const int missionAlternatives = 4;
            var diverse = candidates.OrderByDescending(candidate => PotentialCash(candidate, remainingPrices))
                .GroupBy(MissionCommitments).Where(group => group.Key.Length != 0).Take(missionAlternatives)
                .Select(group => group.First()).ToList();
            return diverse.Concat(ranked).Distinct().Take(CircuitWidth).ToList();
        }

        private static string MissionCommitments(CircuitState state) => string.Join(",",
            state.Shipments.Where(shipment => shipment.Mission.HasValue)
                .Select(shipment => shipment.Mission.Value.Instance.ToInt64()));
    }
}
