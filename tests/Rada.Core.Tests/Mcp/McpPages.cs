using Rada.Core.Mcp;
using Rada.Core.Pages;

namespace Rada.Core.Tests.Mcp;

/// <summary>Small hand-built pages for the projections: only the fields the MCP answers read are meaningful.</summary>
internal static class McpPages
{
    public static McpDataInfo Data { get; } = new(
        "1.0.0+77e5ee56de82c1cd3dd501dca601a57fa7c45afa",
        new DateTimeOffset(2026, 11, 17, 14, 47, 39, TimeSpan.Zero),
        new Dictionary<string, string> { ["parlamint"] = "ParlaMint-UA 4.0.1 (x)" },
        "4.0.1",
        new DateOnly(2019, 8, 29),
        new DateOnly(2023, 11, 10),
        new DateOnly(2019, 8, 29),
        new DateOnly(2026, 10, 16));

    public static IReadOnlyList<FactionInfo> Factions { get; } =
    [
        new(0, "Позафракційні", "Позафракційні", "none"),
        new(1, "Фракція політичної партії \"СЛУГА НАРОДУ\"", "Слуга народу", "faction"),
        new(5, "Фракція політичної партії \"ГОЛОС\"", "Голос", "faction"),
    ];

    public static SpeakerRef Deputy(int radaId, int? faction, string name = "Веніславський Федір Володимирович") =>
        new("person" + radaId, name, [radaId], radaId, faction, "photo", Sources.ParlaMint);

    public static SpeakerRef Guest(string name = "Малюська Денис Леонтійович") => new("guest", name, [], null, null, null, Sources.ParlaMint);

    public static SpeechPage Speech(int ord, SpeakerRef speaker, int excerptLength = 240, string type = "discussion") =>
        new($"q:{ord}", ord, new DateTime(2021, 9, 23, 12, 0, 0).AddMinutes(ord), type, null, 100, [$"seg{ord}"], new string('с', excerptLength), "direct", speaker,
            [new OwnVote(15540, "for", Sources.Vote)], null);

    public static VotePage Vote(int id, string kind, int polarity, bool byFaction = true) =>
        new(id, new DateTime(2021, 9, 23, 13, 0, 0).AddSeconds(id), "Поіменне голосування про проект Закону", kind, polarity, kind == "amendment" ? id : null, null,
            279, 54, 27, 19, 43, polarity >= 0, null, kind,
            byFaction ? [new FactionTally(1, 229, 1, 0, 4, 10), new FactionTally(5, 11, 5, 1, 1, 2), new FactionTally(0, 6, 5, 1, 0, 8)] : [],
            Sources.Vote);

    public static StagePage Stage(long questionId, string stage, IReadOnlyList<VotePage> votes, IReadOnlyList<SpeechPage> speeches, string? number = "5599") =>
        new(questionId, new DateOnly(2021, 9, 23), number, stage, "Проект Закону про запобігання загрозам національній безпеці",
            [new SittingLink("ParlaMint-UA_2021-09-23-m0", "https://www.rada.gov.ua/meeting/stenogr/show/7828.html", Sources.ParlaMint)], votes, speeches);

    public static BillPage Bill(IReadOnlyList<StagePage> stages, IReadOnlyList<BillCard>? others = null, IReadOnlyList<PassingStep>? passings = null) =>
        new(
            new BillFamily("5599", "Проект Закону про запобігання загрозам національній безпеці", "5599",
                [Card("5599", "main", "про запобігання загрозам національній безпеці"), .. others ?? []],
                passings ?? [new PassingStep("5599", new DateOnly(2021, 6, 2), "Одержано Верховною Радою України")], Sources.RadaData),
            stages,
            Factions,
            new AlignmentCounts(1, 0),
            new PageProvenance("1.0.0", DateTimeOffset.UnixEpoch, new Dictionary<string, string>(), "mps-trans_fr"));

    public static BillCard Card(string number, string role, string title) =>
        new(number, number.GetHashCode(StringComparison.Ordinal), role, "Проект Закону", title, new DateOnly(2021, 6, 2), "Президент України", "Безпека і оборона",
            new BillStatus("Закон підписано", new DateOnly(2021, 11, 8)), "http://w1.c1.rada.gov.ua/pls/zweb2/webproc4_1?pf3511=72105", Sources.RadaData);
}
