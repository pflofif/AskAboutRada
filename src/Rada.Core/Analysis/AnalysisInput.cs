using System.Globalization;
using System.Text;

namespace Rada.Core.Analysis;

/// <summary>What a speech is about, as the debate knows it.</summary>
/// <param name="Number">Registration number of the debated item (5599, 5599-П3); null for an item without one.</param>
/// <param name="FamilyKey">The main bill of the family: the law a cancelling resolution is about.</param>
/// <param name="Stage">Debate stage: R1, R1W, R2, CANCEL, REJECT, REPEAT, ADOPTION, OTHER.</param>
/// <param name="SpeechType">discussion, amendment, report, co_report, vote_motive, faction_statement.</param>
/// <param name="AmendmentNo">0 when the speech is not about an amendment.</param>
public sealed record AnalysisSubject(string? Number, string? FamilyKey, string Title, string Stage, string SpeechType, int AmendmentNo);

/// <summary>
/// The user message of the speech analysis prompt (design M3 §4), rendered the same way for every speech:
/// the subject, the stage, the type of speech and the masked paragraphs numbered p1, p2, … as the output cites them.
/// </summary>
public static class AnalysisInput
{
    private static readonly Dictionary<string, string> Stages = new(StringComparer.Ordinal)
    {
        ["R1"] = "перше читання",
        ["R1W"] = "за основу та в цілому",
        ["R2"] = "друге читання",
        ["REPEAT"] = "повторне читання",
        ["CANCEL"] = "постанова про скасування рішення",
        ["REJECT"] = "відхилення чи повернення",
        ["ADOPTION"] = "ухвалення",
        ["OTHER"] = "розгляд",
    };

    private static readonly Dictionary<string, string> SpeechTypes = new(StringComparer.Ordinal)
    {
        ["discussion"] = "обговорення",
        ["amendment"] = "виступ щодо поправки",
        ["report"] = "доповідь",
        ["co_report"] = "співдоповідь",
        ["vote_motive"] = "з мотивів голосування",
        ["faction_statement"] = "виступ від фракції чи групи",
    };

    public static string Render(AnalysisSubject subject, IReadOnlyList<MaskedText> paragraphs)
    {
        var item = $"№ {subject.Number ?? subject.FamilyKey} — {subject.Title}";
        var message = new StringBuilder();
        message.Append(subject.AmendmentNo != 0
            ? $"Предмет розгляду: поправка № {subject.AmendmentNo.ToString(CultureInfo.InvariantCulture)} до законопроєкту {item}"
            : $"Предмет розгляду: {item}").Append('\n');
        message.Append("Етап: ").Append(Stages.GetValueOrDefault(subject.Stage, subject.Stage)).Append('\n');
        message.Append("Тип виступу: ").Append(SpeechTypes.GetValueOrDefault(subject.SpeechType, subject.SpeechType)).Append('\n');
        message.Append('\n').Append("Промова:");
        for (var i = 0; i < paragraphs.Count; i++)
        {
            message.Append('\n').Append(CultureInfo.InvariantCulture, $"[p{i + 1}] {paragraphs[i].Text}");
        }

        return message.ToString();
    }
}
