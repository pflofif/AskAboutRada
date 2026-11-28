using System.Globalization;
using System.Text.RegularExpressions;

namespace Rada.Core.Votes;

public enum VoteKind
{
    /// <summary>Adopt as a basis (first reading).</summary>
    Basis,

    /// <summary>Adopt as a basis and as a whole at once.</summary>
    BasisAndWhole,

    /// <summary>Adopt as a whole (second reading or a resolution).</summary>
    Whole,

    /// <summary>Adopt, stage not stated in the title nor in the chair's words.</summary>
    Adoption,

    Amendment,

    /// <summary>A resolution cancelling the adoption decision (N-П…): "for" means against the bill.</summary>
    CancelResolution,

    /// <summary>Return to the author, reject.</summary>
    ReturnOrReject,

    /// <summary>Send to a repeated first or second reading: neither adoption nor rejection.</summary>
    RepeatReading,

    /// <summary>Accept a proposal of the President to a law he returned (veto stage).</summary>
    PresidentialProposal,

    /// <summary>Remove inconsistencies or approve a clarified wording of an adopted law.</summary>
    Fix,

    IncludeInAgenda,
    ShortenedProcedure,
    ShortenDeadline,
    Signal,
    Procedural,

    /// <summary>No rule matched; listed in unknown_vote_kinds.csv.</summary>
    Other,
}

/// <param name="Polarity">What a "for" vote means for the bill voted on: +1 adopt, −1 against, 0 neither.</param>
/// <param name="AmendmentNo">The amendment number for <see cref="VoteKind.Amendment"/>.</param>
/// <param name="RuleId">The rule that decided, for review and for the quality report.</param>
public sealed record VoteMeaning(VoteKind Kind, int Polarity, int? AmendmentNo, string RuleId);

/// <summary>
/// Classifies a roll-call vote from its chronology title (docs/en/algorithms.md §5). A vote on a bill itself takes its
/// stage from the title after the bill number, else from the chair's words before the result in the
/// transcript. Rules are ordered; the first match wins.
/// </summary>
public static partial class VoteSemantics
{
    public static VoteMeaning Classify(string title, string? chairContext)
    {
        var t = Normalize(title);
        var context = Normalize(chairContext ?? "");

        if (t.StartsWith("сигнальне голосування", StringComparison.Ordinal))
        {
            return new(VoteKind.Signal, 0, null, "signal");
        }

        if (Amendment().Match(t) is { Success: true } amendment)
        {
            return new(VoteKind.Amendment, 0, int.Parse(amendment.Groups["no"].Value, CultureInfo.InvariantCulture), "amendment");
        }

        if (t.Contains("про скасування рішення", StringComparison.Ordinal))
        {
            return new(VoteKind.CancelResolution, -1, null, "cancel_resolution");
        }

        // "включення до порядку денного та прийняття за основу / в цілому" is an adoption.
        if (t.Contains("прийняття", StringComparison.Ordinal) && StageOf(t) is { } combined)
        {
            return combined with { RuleId = "title_adoption" };
        }

        var procedural = t switch
        {
            _ when t.StartsWith("включення до порядку денного", StringComparison.Ordinal) => VoteKind.IncludeInAgenda,
            _ when t.Contains("за скороченою процедурою", StringComparison.Ordinal) => VoteKind.ShortenedProcedure,
            _ when t.StartsWith("скорочення", StringComparison.Ordinal)
                && (t.Contains("терміну", StringComparison.Ordinal) || t.Contains("строк", StringComparison.Ordinal)) => VoteKind.ShortenDeadline,
            _ when t.StartsWith("направлення на повторне", StringComparison.Ordinal) => VoteKind.RepeatReading,
            _ when (t.Contains("пропозиці", StringComparison.Ordinal) && t.Contains("президента україни до закону", StringComparison.Ordinal))
                || t.StartsWith("пропозицію президента", StringComparison.Ordinal) || t.StartsWith("пропозиції президента", StringComparison.Ordinal) => VoteKind.PresidentialProposal,
            _ when t.StartsWith("усунення неузгодженостей", StringComparison.Ordinal) || t.StartsWith("уточнену редакцію", StringComparison.Ordinal) => VoteKind.Fix,
            _ => (VoteKind?)null,
        };
        if (procedural is { } kind)
        {
            return new(kind, 0, null, kind.ToString());
        }

        if (t.StartsWith("повернення на доопрацювання", StringComparison.Ordinal)
            || t.StartsWith("відхилення", StringComparison.Ordinal)
            || t.Contains("постанови про відхилення", StringComparison.Ordinal))
        {
            return new(VoteKind.ReturnOrReject, -1, null, "return_or_reject");
        }

        if (t.StartsWith("проект закону", StringComparison.Ordinal) || t.StartsWith("проект постанови", StringComparison.Ordinal)
            || t.StartsWith("проект заяви", StringComparison.Ordinal) || t.StartsWith("закон україни", StringComparison.Ordinal))
        {
            // The roll-call title states what was put to the vote after the number: "(№5599) - за основу".
            // It goes first: the chair's words before the vote can name another stage too ("комітет
            // пропонує за основу і в цілому … ставлю на голосування за основу").
            if (StatedStage().Match(t) is { Success: true } stated && FromStatedStage(stated.Groups["stage"].Value) is { } fromTitle)
            {
                return fromTitle;
            }

            if (StageOf(context) is { } fromChair)
            {
                return fromChair with { RuleId = "chair_context" };
            }

            return t.Contains("постанови про прийняття за основу", StringComparison.Ordinal)
                ? new(VoteKind.Basis, 1, null, "title_resolution_basis")
                : new(VoteKind.Adoption, 1, null, "title_bill");
        }

        // Personnel and similar resolutions are adopted in one vote.
        if (SingleVoteResolutions.Any(prefix => t.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return new(VoteKind.Whole, 1, null, "title_single_vote_resolution");
        }

        if (ProceduralPrefixes.Any(prefix => t.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return new(VoteKind.Procedural, 0, null, "procedural");
        }

        return new(VoteKind.Other, 0, null, "unmatched");
    }

    /// <summary>
    /// The stage of an adopted bill vote from the bill's passage that day ("Прийнято за основу …",
    /// "Закон прийнято"), when neither the title nor the chair named it.
    /// </summary>
    public static VoteMeaning? FromPassings(IEnumerable<string> passingTitles)
    {
        var titles = passingTitles.Select(p => p.ToLower(CultureInfo.GetCultureInfo("uk-UA"))).ToList();
        var basis = titles.Any(p => p.Contains("за основу", StringComparison.Ordinal) || p.Contains("в першому читанні", StringComparison.Ordinal));
        var whole = titles.Any(p => p is "закон прийнято" or "постанову прийнято");
        return (basis, whole) switch
        {
            (true, true) => new(VoteKind.BasisAndWhole, 1, null, "passing_basis_and_whole"),
            (true, false) => new(VoteKind.Basis, 1, null, "passing_basis"),
            (false, true) => new(VoteKind.Whole, 1, null, "passing_whole"),
            _ => null,
        };
    }

    private static readonly string[] SingleVoteResolutions =
    [
        "дострокове припинення", "припинення повноважень", "обрання", "призначення", "звільнення", "надання згоди", "зміни в складі", "зміни до складу",
    ];

    private static readonly string[] ProceduralPrefixes =
    [
        "підтримку запиту", "направлення запиту", "направлення депутатського запиту", "попередню підтримку", "негайне підписання",
        "розгляд ", "рейтингове голосування", "пропозицію ", "доручення", "визначення невідкладн",
        "визнання невідкладн", "процедуру розгляду", "продовження", "перехід до", "зміну порядку", "зміну черговості", "порядок роботи",
        "порядок розгляду", "роботу без", "скасування перерви", "оголошення перерви", "застосування особливої", "відсторонення",
        "зняття з", "відкликання", "направлення на",
    ];

    /// <summary>
    /// What the title states after the bill number: an adoption stage ("за основу з доопрацюванням …",
    /// "у другому читанні та в цілому"), a return to the author or a repeated reading.
    /// </summary>
    private static VoteMeaning? FromStatedStage(string stage)
    {
        if (stage.StartsWith("повернення на доопрацювання", StringComparison.Ordinal) || stage.StartsWith("відхилення", StringComparison.Ordinal))
        {
            return new(VoteKind.ReturnOrReject, -1, null, "title_stage");
        }

        if (stage.StartsWith("направлення на повторне", StringComparison.Ordinal))
        {
            return new(VoteKind.RepeatReading, 0, null, "title_stage");
        }

        return StageOf(stage) is { } adoption ? adoption with { RuleId = "title_stage" } : null;
    }

    /// <summary>The adoption stage named in a text: "за основу та в цілому", "за основу", "в цілому", "у першому читанні".</summary>
    private static VoteMeaning? StageOf(string text)
    {
        if (text.Contains("за основу та в цілому", StringComparison.Ordinal) || text.Contains("за основу і в цілому", StringComparison.Ordinal)
            || text.Contains("в першому читанні та в цілому", StringComparison.Ordinal) || text.Contains("у першому читанні та в цілому", StringComparison.Ordinal))
        {
            return new(VoteKind.BasisAndWhole, 1, null, "");
        }

        if (text.Contains("за основу", StringComparison.Ordinal) || text.Contains("в першому читанні", StringComparison.Ordinal)
            || text.Contains("у першому читанні", StringComparison.Ordinal))
        {
            return new(VoteKind.Basis, 1, null, "");
        }

        if (text.Contains("в цілому", StringComparison.Ordinal) || text.Contains("у цілому", StringComparison.Ordinal)
            || text.Contains("у другому читанні", StringComparison.Ordinal) || text.Contains("в другому читанні", StringComparison.Ordinal))
        {
            return new(VoteKind.Whole, 1, null, "");
        }

        return null;
    }

    /// <summary>
    /// Lower case, single spaces, without the "Поіменне голосування про / щодо" prefix; the 2019
    /// spelling "проєкт", used in titles from late 2023, becomes "проект".
    /// </summary>
    private static string Normalize(string text)
    {
        var lower = Whitespace().Replace(text.ToLower(CultureInfo.GetCultureInfo("uk-UA")), " ").Trim();
        return Prefix().Replace(lower, "").Replace("проєкт", "проект", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^(поіменне|відкрите) голосування\s+(про|щодо)\s+")]
    private static partial Regex Prefix();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"поправк\w*\s*№\s*(?<no>\d+)")]
    private static partial Regex Amendment();

    [GeneratedRegex(@"\(№\s*[^)]*\)\s*[-–]\s*(?<stage>[^()]+)$")]
    private static partial Regex StatedStage();
}
