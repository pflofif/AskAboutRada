namespace Rada.Core.Analysis;

/// <summary>Which speeches the model reads (design M3 §2, §4).</summary>
public static class AnalysisScope
{
    /// <summary>
    /// Shorter speeches are mostly an amendment author's name or "прошу підтримати": an amendment speech keeps
    /// its type even when it is procedural (1 033 of them on 2026-10-31).
    /// </summary>
    public const int MinWords = 25;

    /// <summary>Longer ones are dozens of remarks in an amendment marathon, not one speech; v1 does not read them.</summary>
    public const int MaxWords = 1500;

    /// <summary>Every speech type but procedural remarks.</summary>
    public static IReadOnlyList<string> SpeechTypes { get; } = ["report", "co_report", "discussion", "amendment", "vote_motive", "faction_statement"];

    /// <summary>
    /// The M3 set: 5599 and twenty families, two from each of the eight largest rubrics of the bill register and one
    /// from each of the other four (research/spikes/m3_bills.sql, chosen on 2026-10-25).
    /// </summary>
    public static IReadOnlyList<string> M3Families { get; } =
    [
        "5599",
        "3450", "5156", "1053", "1109", "2289", "2428", "2494", "3663", "1011", "9158",
        "2572", "3913", "2153", "6156", "3856", "9131", "3952", "0115", "0008", "5382",
    ];
}

/// <summary>What became of one call: ok, invalid after the repair attempt, or an error (connection, timeout).</summary>
public enum AnalysisRunStatus { Ok, Invalid, Error }
