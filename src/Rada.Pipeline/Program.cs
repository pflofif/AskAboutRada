using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Rada.Pipeline;
using Rada.Pipeline.Reports;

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

var align = new Command("align", "Assign utterances to agenda questions and anchor votes in the transcript");
align.SetAction((parse, ct) => PipelineHost.RunAsync("align", needsDatabase: true,
    (services, token) => Stages.AlignAsync(services, parse.GetRequiredValue(dataOption), token), ct));

var debates = new Command("debates", "Classify votes and build debates and speeches from aligned utterances");
debates.SetAction((parse, ct) => PipelineHost.RunAsync("debates", needsDatabase: true,
    (services, token) => Stages.DebatesAsync(services, parse.GetRequiredValue(dataOption), token), ct));

var materialize = new Command("materialize", "Build the bill and deputy pages the API serves");
materialize.SetAction((_, ct) => PipelineHost.RunAsync("materialize", needsDatabase: true, Stages.MaterializeAsync, ct));

var reportOutput = new Option<FileInfo>("--out")
{
    Description = "Where to write the report",
    DefaultValueFactory = _ => new FileInfo(Path.Combine("docs", "reports", "data-quality.md")),
};
var report = new Command("report", "Write the data-quality report (docs/reports/data-quality.md)") { reportOutput };
report.SetAction((parse, ct) => PipelineHost.RunAsync("report", needsDatabase: true,
    (services, token) => Stages.ReportAsync(services, parse.GetRequiredValue(dataOption), parse.GetRequiredValue(reportOutput), token), ct));

var billNumber = new Argument<string>("number") { Description = "Registration number of a bill, e.g. 5599" };
var billOutput = new Option<FileInfo?>("--out") { Description = "Write the JSON to a file instead of the console" };
var bill = new Command("bill", "Print the page of a bill family, built from the database as it is now, without any LLM") { billNumber, billOutput };
bill.SetAction((parse, ct) => PipelineHost.RunAsync("bill", needsDatabase: true,
    (services, token) => Stages.BillAsync(services, parse.GetRequiredValue(billNumber), parse.GetValue(billOutput), token), ct));

var goldOutput = new Option<DirectoryInfo>("--out")
{
    Description = "Directory for the gold-set templates",
    DefaultValueFactory = _ => new DirectoryInfo(Path.Combine("eval", "gold")),
};
var sampleGold = new Command("sample-gold", "Write CSV templates for manual gold sets (never overwrites)") { goldOutput };
sampleGold.SetAction((parse, ct) => PipelineHost.RunAsync("sample-gold", needsDatabase: true,
    (services, token) => services.GetRequiredService<GoldSampleStage>().RunAsync(parse.GetRequiredValue(goldOutput), token), ct));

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
    await Stages.AlignAsync(services, data, token);
    await Stages.DebatesAsync(services, data, token);
    await Stages.MaterializeAsync(services, token);
    await Stages.ReportAsync(services, data, new FileInfo(Path.Combine("docs", "reports", "data-quality.md")), token);
}, ct));

var root = new RootCommand("AskAboutRada build pipeline") { dataOption, forceOption, fetch, migrate, ingestParlaMint, ingestRada, linkPersons, align, debates, materialize, report, bill, sampleGold, all };
return await root.Parse(args).InvokeAsync();
