using System.Globalization;
using Rada.Core.Pages;

namespace Rada.Web;

/// <summary>Ukrainian labels for the codes the pages carry. An unknown code is shown as it is.</summary>
public static class Labels
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    public static string Stage(string stage) => stage switch
    {
        "R1" => "Перше читання",
        "R1W" => "За основу та в цілому",
        "R2" => "Друге читання",
        "REPEAT" => "Повторне читання",
        "ADOPTION" => "Ухвалення",
        "REJECT" => "Відхилення або повернення",
        "CANCEL" => "Постанови про скасування рішення",
        "OTHER" => "Розгляд",
        _ => stage,
    };

    public static string SpeechType(string type) => type switch
    {
        "report" => "Доповідь",
        "co_report" => "Співдоповідь",
        "amendment" => "Поправка",
        "vote_motive" => "З мотивів голосування",
        "faction_statement" => "Від фракції",
        "discussion" => "Обговорення",
        "procedural" => "Процедурне",
        _ => type,
    };

    public static string VoteKind(string? kind, int? amendmentNo = null) => kind switch
    {
        "basis" => "за основу",
        "basis_and_whole" => "за основу та в цілому",
        "whole" => "в цілому",
        "adoption" => "ухвалення",
        "amendment" => amendmentNo is { } n ? $"поправка № {n}" : "поправка",
        "cancel_resolution" => "постанова про скасування рішення",
        "return_or_reject" => "повернення або відхилення",
        "repeat_reading" => "на повторне читання",
        "include_in_agenda" => "включення до порядку денного",
        "shortened_procedure" => "скорочена процедура",
        "shorten_deadline" => "скорочення строків",
        "signal" => "сигнальне",
        "procedural" => "процедурне",
        "presidential_proposal" => "пропозиції Президента",
        "fix" => "усунення неузгодженостей",
        "registration" => "реєстрація",
        null or "other" => "інше",
        _ => kind,
    };

    public static string Choice(string choice) => choice switch
    {
        "for" => "За",
        "against" => "Проти",
        "abstain" => "Утримався",
        "not_voting" => "Не голосував",
        "absent" => "Відсутній",
        "present" => "Присутній",
        _ => choice,
    };

    public static string Role(string? role) => role switch
    {
        "main" => "основний",
        "alternative" => "альтернативний",
        "revised" => "доопрацьований",
        "resolution" => "постанова",
        _ => "",
    };

    public static string Verdict(string verdict) => verdict switch
    {
        "with" => "як більшість фракції",
        "against" => "не як більшість фракції",
        _ => "",
    };

    public static string Decision(bool? adopted) => adopted switch
    {
        true => "✔ прийнято",
        false => "✘ не прийнято",
        null => "",
    };

    /// <summary>A speech's stance as a model read it; a speech not about the subject has none on it.</summary>
    public static string Stance(string label, string target) => target switch
    {
        "procedure" => "про процедуру",
        "other_bill" => "про інше",
        _ => label switch
        {
            "pro" => "за",
            "con" => "проти",
            "conditional" => "за умови",
            "neutral" => "нейтрально",
            "unclear" => "неясно",
            _ => label,
        },
    };

    /// <summary>The model and prompt behind a conclusion, without the provider prefix, and a reminder that its quality is not measured yet.</summary>
    public static string ModelNote(SpeechAnalysisPage analysis) =>
        $"{analysis.Model[(analysis.Model.IndexOf(':', StringComparison.Ordinal) + 1)..]} · промпт {analysis.PromptVersion} · якість ще не виміряно";

    public static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Date(DateTime time) => time.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Time(DateTime time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Number(int value) => value.ToString("N0", Uk);

    public static string Percent(int part, int whole) =>
        whole == 0 ? "—" : (100.0 * part / whole).ToString("0.0", Uk) + " %";

    /// <summary>"1 виступ", "3 виступи", "5 виступів".</summary>
    public static string Count(int n, string one, string few, string many)
    {
        var (last, lastTwo) = (n % 10, n % 100);
        var word = last == 1 && lastTwo != 11 ? one : last is >= 2 and <= 4 && lastTwo is < 12 or > 14 ? few : many;
        return $"{Number(n)} {word}";
    }
}
