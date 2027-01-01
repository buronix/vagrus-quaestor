namespace VagrusQuaestor;

/** <summary>Classifies pending completions with an explicit delay as story waits.</summary> */
internal static class MissionWaitRules
{
    internal static int? RemainingDays(int today, int completionDay, int delayDays, bool completesObjective) =>
        completesObjective && delayDays > 0 && today > 0 && completionDay > today ? completionDay - today : null;

    internal static bool IsNearCompletion(int remainingDays) => remainingDays <= 7;
}
