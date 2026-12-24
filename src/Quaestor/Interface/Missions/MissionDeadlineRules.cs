namespace VagrusQuaestor;

/** <summary>Recognizes pending deadlines whose failure effect is known.</summary> */
internal static class MissionDeadlineRules
{
    internal const int ExtensionDays = 30;
    private const string ArdentChapter = "3DR3RC7hZfQUxEYq";

    internal static bool IsPending(int due, int today, bool fired = false) =>
        !fired && today > 0 && due >= today && due <= int.MaxValue - ExtensionDays;

    internal enum DeadlineUrgency { Distant, Approaching, Urgent }

    internal static DeadlineUrgency Urgency(int remainingDays) => remainingDays <= 7 ? DeadlineUrgency.Urgent :
        remainingDays <= 30 ? DeadlineUrgency.Approaching : DeadlineUrgency.Distant;

    /** <summary>Maps the verified body-hunt timeout to its chapter, independently of localized text.</summary> */
    internal static string JournalTarget(string journal, bool marksFailed, string variable, string value, bool assignsValue) =>
        marksFailed && !string.IsNullOrEmpty(journal) ? journal :
        assignsValue && variable == "opiterbodyhunttimer" && value == "1" ? ArdentChapter : null;
}
