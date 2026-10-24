using System.CommandLine;
using Rada.Pipeline;

var dataOption = new Option<DirectoryInfo>("--data")
{
    Description = "Data directory containing parlamint/ and rada/",
    DefaultValueFactory = _ => new DirectoryInfo("data"),
    Recursive = true,
};

var forceOption = new Option<bool>("--force")
{
    Description = "Re-read source files even if they have not changed since the last run",
    Recursive = true,
};

var fetch = new Command("fetch", "Download Rada open data into <data>/rada and write <data>/manifest.json");
fetch.SetAction((parse, ct) => PipelineHost.RunAsync("fetch", needsDatabase: false,
    (services, token) => Stages.FetchAsync(services, parse.GetRequiredValue(dataOption), token), ct));

var migrate = new Command("migrate", "Create or update the database schema");
migrate.SetAction((_, ct) => PipelineHost.RunAsync("migrate", needsDatabase: true, Stages.MigrateAsync, ct));

var ingestParlaMint = new Command("ingest-parlamint", "Load the ParlaMint registry and transcripts");
ingestParlaMint.SetAction((parse, ct) => PipelineHost.RunAsync("ingest-parlamint", needsDatabase: true,
    (services, token) => Stages.IngestParlaMintAsync(services, parse.GetRequiredValue(dataOption), parse.GetValue(forceOption), token), ct));

var ingestRada = new Command("ingest-rada", "Load deputies, the agenda, bills and the chronology with roll-call votes");
ingestRada.SetAction((parse, ct) => PipelineHost.RunAsync("ingest-rada", needsDatabase: true,
    (services, token) => Stages.IngestRadaAsync(services, parse.GetRequiredValue(dataOption), parse.GetValue(forceOption), token), ct));

var linkPersons = new Command("link-persons", "Link ParlaMint persons to roll-call ids");
linkPersons.SetAction((parse, ct) => PipelineHost.RunAsync("link-persons", needsDatabase: true,
    (services, token) => Stages.LinkPersonsAsync(services, parse.GetRequiredValue(dataOption), token), ct));

var all = new Command("all", "Run every stage in order");
all.SetAction((parse, ct) => PipelineHost.RunAsync("all", needsDatabase: true, async (services, token) =>
{
    var data = parse.GetRequiredValue(dataOption);
    var force = parse.GetValue(forceOption);
    await Stages.FetchAsync(services, data, token);
    await Stages.MigrateAsync(services, token);
    await Stages.IngestParlaMintAsync(services, data, force, token);
    await Stages.IngestRadaAsync(services, data, force, token);
    await Stages.LinkPersonsAsync(services, data, token);
}, ct));

var root = new RootCommand("AskAboutRada build pipeline") { dataOption, forceOption, fetch, migrate, ingestParlaMint, ingestRada, linkPersons, all };
return await root.Parse(args).InvokeAsync();
