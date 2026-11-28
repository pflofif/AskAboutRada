namespace Rada.Pipeline.Fetch;

/// <summary>A file of the Rada open data portal, stored under <c>data/rada/</c>.</summary>
/// <param name="Path">Local path relative to <c>data/rada/</c>, with forward slashes.</param>
/// <param name="UrlPath">Path relative to <see cref="RadaOpenDataCatalog.BaseUri"/>.</param>
/// <param name="Unzip">Extract the archive next to it, into a folder with the same name.</param>
public sealed record RadaFile(string Path, string UrlPath, bool Unzip = false);

/// <summary>The IX convocation datasets the pipeline uses. See docs/en/analysis/v1_audit_and_knowledge_map.md §6.2.</summary>
public static class RadaOpenDataCatalog
{
    public static Uri BaseUri { get; } = new("https://data.rada.gov.ua/ogd/");

    public static IReadOnlyList<RadaFile> Files { get; } =
    [
        // Chronology: questions → speech / vote / registration events with exact times and roll-call results.
        new("ppz/readme.txt", "zal/ppz/skl9/readme.txt"),
        new("ppz/chron-json.zip", "zal/ppz/skl9/chron-json.zip", Unzip: true),
        new("ppz/plenary_vote_results-skl9.zip", "zal/ppz/skl9/plenary_vote_results-skl9.zip", Unzip: true),
        new("ppz/plenary_event_question-skl9.zip", "zal/ppz/skl9/plenary_event_question-skl9.zip", Unzip: true),
        new("ppz/plenary_agenda-skl9-json.zip", "zal/ppz/skl9/plenary_agenda-skl9-json.zip", Unzip: true),
        new("ppz/plenary_reporter_question-skl9-json.zip", "zal/ppz/skl9/plenary_reporter_question-skl9-json.zip", Unzip: true),
        new("ppz/plenary_deputies-skl9.json", "zal/ppz/skl9/plenary_deputies-skl9.json"),

        // Dictionaries: agenda questions with registration numbers and reporters, faction codes, deputies, sitting dates.
        new("ppz/dict/agendas_9_skl-json.zip", "zal/ppz/skl9/dict/agendas_9_skl-json.zip", Unzip: true),
        new("ppz/dict/factions.json", "zal/ppz/skl9/dict/factions.json"),
        new("ppz/dict/mps.json", "zal/ppz/skl9/dict/mps.json"),
        new("ppz/dict/dates.txt", "zal/ppz/skl9/dict/dates.txt"),

        // Structure descriptions of the datasets above.
        new("ppz/stru/chron-stru.xsd", "zal/ppz/stru/chron-stru.xsd"),
        new("ppz/stru/factions-stru.xsd", "zal/ppz/stru/factions-stru.xsd"),
        new("ppz/stru/mps-stru.xsd", "zal/ppz/stru/mps-stru.xsd"),
        new("ppz/stru/agendas-stru.xsd", "zal/ppz/stru/agendas-stru.xsd"),

        // Deputies: rada_id, photo_id, birthday, posts.
        new("mps/mps09-data-json.zip", "mps/skl9/mps09-data-json.zip", Unzip: true),
        new("mps/mp-posts.zip", "mps/skl9/mp-posts.zip", Unzip: true),

        // Faction membership with exact times. The faction code in roll-call results is the membership
        // at the time the chronology file was regenerated (mostly 2024–2026), not at the time of the vote.
        new("mps/mps-trans_fr.csv", "zal/mps/mps-trans_fr.csv"),

        // Bills and their passage.
        new("zpr/bills_main-skl9-json.zip", "zpr/skl9/bills_main-skl9-json.zip", Unzip: true),
        new("zpr/bills_passings-skl9.zip", "zpr/skl9/bills_passings-skl9.zip", Unzip: true),
    ];
}
