using Rada.Core.Analysis;

namespace Rada.Core.Tests.Analysis;

/// <summary>Snapshots of the model's input: a change here is a change of the prompt and needs a new evaluation report.</summary>
public class AnalysisInputTests
{
    private const string Title = "Проект Закону про запобігання загрозам національній безпеці, пов'язаним із надмірним впливом осіб, які мають значну економічну або політичну вагу в суспільному житті (олігархів)";

    private static readonly MaskedText[] Paragraphs =
    [
        new("Шановні колеги, депутатська група [ФРАКЦІЯ] обов’язково підтримає законопроект.", []),
        new("Дякую.", []),
    ];

    [Fact]
    public void Speech_on_a_bill_names_the_bill_the_stage_and_the_type()
    {
        var message = AnalysisInput.Render(new AnalysisSubject("5599", "5599", Title, "R1", "discussion", 0), Paragraphs);

        Assert.Equal($"""
            Предмет розгляду: № 5599 — {Title}
            Етап: перше читання
            Тип виступу: обговорення

            Промова:
            [p1] Шановні колеги, депутатська група [ФРАКЦІЯ] обов’язково підтримає законопроект.
            [p2] Дякую.
            """.ReplaceLineEndings("\n"), message);
    }

    [Fact]
    public void Speech_on_an_amendment_names_the_amendment()
    {
        var message = AnalysisInput.Render(new AnalysisSubject("5599", "5599", Title, "R2", "amendment", 38), Paragraphs[..1]);

        Assert.StartsWith($"Предмет розгляду: поправка № 38 до законопроєкту № 5599 — {Title}\nЕтап: друге читання\nТип виступу: виступ щодо поправки\n", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Item_without_a_number_is_named_by_its_family()
    {
        var message = AnalysisInput.Render(new AnalysisSubject(null, "5599", Title, "OTHER", "report", 0), Paragraphs[..1]);

        Assert.StartsWith($"Предмет розгляду: № 5599 — {Title}\nЕтап: розгляд\nТип виступу: доповідь\n", message, StringComparison.Ordinal);
    }
}
