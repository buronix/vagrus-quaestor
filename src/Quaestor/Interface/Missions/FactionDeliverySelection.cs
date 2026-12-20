using System;
using System.Collections.Generic;
using System.Linq;

namespace VagrusQuaestor;

/**
    <summary>Selects a feasible set of local deliveries, preferring total faction reputation.</summary>
*/
internal static class FactionDeliverySelection
{
    internal readonly record struct Delivery(IntPtr Instance, int Reputation, int Reward,
        int Deadline, IReadOnlyDictionary<string, int> Requirements);

    /**
        <summary>Finds the best combination within the available cargo and item quantities.</summary>
    */
    internal static IReadOnlyList<Delivery> Select(IReadOnlyList<Delivery> deliveries,
        IReadOnlyDictionary<string, int> inventory)
    {
        var ordered = deliveries.OrderByDescending(delivery => delivery.Reputation)
            .ThenBy(delivery => delivery.Deadline)
            .ThenByDescending(delivery => delivery.Reward).ToArray();
        var remaining = new Dictionary<string, int>(inventory);
        var selected = new List<Delivery>();
        var best = new List<Delivery>();
        long bestReputation = 0;
        long bestReward = 0;
        var possibleReputation = new long[ordered.Length + 1];
        for (int i = ordered.Length - 1; i >= 0; i--)
            possibleReputation[i] = possibleReputation[i + 1] + Math.Max(0, ordered[i].Reputation);
        Search(0, 0, 0);
        return best;

        void Search(int index, long reputation, long reward)
        {
            long upper = reputation + possibleReputation[index];
            if (upper < bestReputation ||
                (upper == bestReputation && selected.Count + ordered.Length - index < best.Count))
                return;
            if (index == ordered.Length)
            {
                if (reputation > bestReputation ||
                    (reputation == bestReputation && (selected.Count > best.Count ||
                    (selected.Count == best.Count && reward > bestReward))))
                {
                    best = new List<Delivery>(selected);
                    bestReputation = reputation;
                    bestReward = reward;
                }
                return;
            }
            var delivery = ordered[index];
            if (delivery.Requirements.All(requirement =>
                    remaining.TryGetValue(requirement.Key, out int units) && units >= requirement.Value))
            {
                foreach (var requirement in delivery.Requirements) remaining[requirement.Key] -= requirement.Value;
                selected.Add(delivery);
                Search(index + 1, reputation + Math.Max(0, delivery.Reputation), reward + delivery.Reward);
                selected.RemoveAt(selected.Count - 1);
                foreach (var requirement in delivery.Requirements) remaining[requirement.Key] += requirement.Value;
            }
            Search(index + 1, reputation, reward);
        }
    }
}
