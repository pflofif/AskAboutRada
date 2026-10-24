using System.CommandLine;
using Rada.Pipeline;

var dataOption = new Option<DirectoryInfo>("--data")
{
    Description = "Data directory containing parlamint/ and rada/",
    DefaultValueFactory = _ => new DirectoryInfo("data"),
    Recursive = true,
};

var fetch = new Command("fetch", "Download Rada open data into <data>/rada and write <data>/manifest.json");
fetch.SetAction((parse, ct) => PipelineHost.RunAsync("fetch", needsDatabase: false,
    (services, token) => Stages.FetchAsync(services, parse.GetRequiredValue(dataOption), token), ct));

var migrate = new Command("migrate", "Create or update the database schema");
migrate.SetAction((_, ct) => PipelineHost.RunAsync("migrate", needsDatabase: true, Stages.MigrateAsync, ct));

var all = new Command("all", "Run every stage in order");
all.SetAction((parse, ct) => PipelineHost.RunAsync("all", needsDatabase: true, async (services, token) =>
{
    await Stages.FetchAsync(services, parse.GetRequiredValue(dataOption), token);
    await Stages.MigrateAsync(services, token);
}, ct));

var root = new RootCommand("AskAboutRada build pipeline") { dataOption, fetch, migrate, all };
return await root.Parse(args).InvokeAsync();
