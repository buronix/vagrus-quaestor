using System;
using System.Collections.Generic;

namespace VagrusQuaestor;

internal static partial class TradePlanner
{
    internal readonly record struct MissionCargo(string GoodsId, string Name, int Units, int StackSize, bool ShortOnSpace);
    internal readonly record struct MissionOffer(IntPtr Instance, string FactionId, string FactionName, string Destination,
        int Reward, IReadOnlyList<MissionCargo> Cargo, bool CanTake, int Deadline = 0, int RouteDays = 0,
        int Reputation = 0);
    internal readonly record struct MissionAcceptance(IntPtr Instance, string FactionId, string FactionName,
        string Destination, int Reward, IReadOnlyList<MissionCargo> Cargo, string Pending, int Deadline, int RouteDays,
        int Reputation = 0);

    /**
        <summary>Estimates arrival from movement distance, the remaining daily movement and the travel budget.</summary>
    */
    public static int? EstimateTravelDays(long movement, int remainingToday, int dailyMovement)
    {
        if (dailyMovement <= 0) return null;
        long remaining = Math.Max(0, movement - Math.Max(0, remainingToday));
        return (int)Math.Min(int.MaxValue, (remaining + dailyMovement - 1) / dailyMovement);
    }

    /**
        <summary>Identifies deadlines close to or below the estimated journey time.</summary>
    */
    public static bool HasTightDeadline(int deadline, int? routeDays) =>
        deadline > 0 && routeDays is >= 0 && routeDays <= deadline &&
        5L * (deadline - routeDays.Value) < deadline;
}
