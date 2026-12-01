using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Rada.Analysis;
using Rada.Core.Analysis;
using Rada.Pipeline;
using Rada.Pipeline.Analysis;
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

var billsOption = new Option<string[]>("--bills")
{
    Description = "Bill families to analyse, by the number of the main bill, e.g. 5599",
    AllowMultipleArgumentsPerToken = true,
};
var setOption = new Option<string?>("--set") { Description = "A named set of families: m3 is 5599 and twenty more (design M3 §2)" };
setOption.AcceptOnlyFromAmong("m3");
var everyFamilyOption = new Option<bool>("--all") { Description = "Every bill family" };
var modelOption = new Option<string>("--model") { Description = "The Ollama model", DefaultValueFactory = _ => "qwen3:8b" };
var runsOption = new Option<int>("--runs") { Description = "Runs per speech; the stance is their majority", DefaultValueFactory = _ => 1 };
var temperatureOption = new Option<double>("--temperature") { Description = "Sampling temperature; with 0 every run gives the same answer", DefaultValueFactory = _ => 0 };
var maxCallsOption = new Option<int?>("--max-calls") { Description = "Stop after this many calls; the next run goes on from there" };
var maxMinutesOption = new Option<int?>("--max-minutes") { Description = "Stop after this many minutes; the next run goes on from there" };
var dryRunOption = new Option<bool>("--dry-run") { Description = "Count the calls to make and estimate the time, without calling the model" };
var analyze = new Command("analyze", "Ask the local model for the arguments and stance of each speech, then verify the quotes")
{
    billsOption, setOption, everyFamilyOption, modelOption, runsOption, temperatureOption, maxCallsOption, maxMinutesOption, dryRunOption,
};
analyze.Validators.Add(result =>
{
    var selections = (result.GetValue(billsOption) is { Length: > 0 } ? 1 : 0) + (result.GetValue(setOption) is null ? 0 : 1) + (result.GetValue(everyFamilyOption) ? 1 : 0);
    if (selections != 1)
    {
        result.AddError("Choose the speeches with exactly one of --bills, --set or --all.");
    }
});
runsOption.Validators.Add(result =>
{
    if (result.GetValueOrDefault<int>() < 1)
    {
        result.AddError("--runs must be at least 1.");
    }
});
analyze.SetAction((parse, ct) => PipelineHost.RunAsync("analyze", needsDatabase: true, (services, token) =>
{
    IReadOnlyCollection<string>? families = parse.GetValue(everyFamilyOption) ? null
        : parse.GetValue(setOption) is "m3" ? AnalysisScope.M3Families
        : parse.GetRequiredValue(billsOption);
    var request = new AnalyzeRequest(families, parse.GetRequiredValue(modelOption), new AnalysisSettings(parse.GetValue(temperatureOption)),
        parse.GetValue(runsOption), parse.GetValue(maxCallsOption),
        parse.GetValue(maxMinutesOption) is { } minutes ? TimeSpan.FromMinutes(minutes) : null, parse.GetValue(dryRunOption));
    return Stages.AnalyzeAsync(services, request, token);
}, ct));

var verifyQuotes = new Command("verify-quotes", "Check the quotes of every stored run against the speeches again and tally the stances, without calls");
verifyQuotes.SetAction((_, ct) => PipelineHost.RunAsync("verify-quotes", needsDatabase: true, Stages.VerifyQuotesAsync, ct));

var reportOutput = new Option<FileInfo>("--out")
{
    Description = "Where to write the report",
    DefaultValueFactory = _ => new FileInfo(Path.Combine("docs", "en", "reports", "data-quality.md")),
};
var report = new Command("report", "Write the data-quality report (docs/en/reports/data-quality.md and docs/uk/reports/data-quality.md)") { reportOutput };
report.SetAction((parse, ct) => PipelineHost.RunAsync("report", needsDatabase: true,
    (services, token) => Stages.ReportAsync(services, parse.GetRequiredValue(dataOption), parse.GetRequiredValue(reportOutput), token), ct));

// The analysis to report on or review: the one the pages show (Analysis:Pages), unless a model or temperature is given.
Option<string?> AnalysedModel() => new("--model") { Description = "The Ollama model of the analysis; by default the one the pages show" };
Option<double?> AnalysedTemperature() => new("--temperature") { Description = "The temperature of the analysis; by default the one the pages show" };

var analysisReportModel = AnalysedModel();
var analysisReportTemperature = AnalysedTemperature();
var analysisReportOutput = new Option<DirectoryInfo>("--out")
{
    Description = "Directory for the report: the English one goes to its en folder, the Ukrainian one to uk",
    DefaultValueFactory = _ => new DirectoryInfo(Path.Combine("eval", "reports")),
};
var analysisReport = new Command("analysis-report", "Write the evaluation report of an analysis configuration to eval/reports, without calls")
{
    analysisReportModel, analysisReportTemperature, analysisReportOutput,
};
analysisReport.SetAction((parse, ct) => PipelineHost.RunAsync("analysis-report", needsDatabase: true,
    (services, token) => Stages.AnalysisReportAsync(services, parse.GetValue(analysisReportModel), parse.GetValue(analysisReportTemperature),
        parse.GetRequiredValue(analysisReportOutput), token), ct));

var reviewBills = new Option<string[]>("--bills")
{
    Description = "Bill families to review, by the number of the main bill",
    AllowMultipleArgumentsPerToken = true,
    DefaultValueFactory = _ => ["5599"],
};
var reviewModel = AnalysedModel();
var reviewTemperature = AnalysedTemperature();
var reviewOutput = new Option<DirectoryInfo>("--out")
{
    Description = "Directory for the review CSV",
    DefaultValueFactory = _ => new DirectoryInfo(Path.Combine("eval", "review")),
};
var reviewBlind = new Option<bool>("--blind")
{
    Description = "Leave out the model's conclusion, so a person labels stance and target without seeing it",
};
var exportReview = new Command("export-review", "Write a CSV for a person to judge the analysis of bill families (never overwrites)")
{
    reviewBills, reviewModel, reviewTemperature, reviewOutput, reviewBlind,
};
exportReview.SetAction((parse, ct) => PipelineHost.RunAsync("export-review", needsDatabase: true,
    (services, token) => Stages.ExportReviewAsync(services, parse.GetRequiredValue(reviewBills), parse.GetValue(reviewModel),
        parse.GetValue(reviewTemperature), parse.GetRequiredValue(reviewOutput), parse.GetValue(reviewBlind), token), ct));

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
    await Stages.ReportAsync(services, data, new FileInfo(Path.Combine("docs", "en", "reports", "data-quality.md")), token);
}, ct));

var root = new RootCommand("AskAboutRada build pipeline")
{
    dataOption, forceOption, fetch, migrate, ingestParlaMint, ingestRada, linkPersons, align, debates, materialize, report, bill, sampleGold, all,
    analyze, verifyQuotes, analysisReport, exportReview,
};
return await root.Parse(args).InvokeAsync();
