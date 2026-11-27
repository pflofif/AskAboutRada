using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

// PostgreSQL 18 with pgvector. Not WithDataVolume(): for the "pg18" tag it mounts /var/lib/postgresql/data,
// which PostgreSQL 18+ images refuse; they keep data in a version subfolder of /var/lib/postgresql.
var postgres = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "pg18")
    .WithVolume("askaboutrada-postgres-data", "/var/lib/postgresql")
    .WithLifetime(ContainerLifetime.Persistent);

var rada = postgres.AddDatabase("rada");

// The build pipeline is long and, from M3 on, spends money on LLM calls, so it only runs on demand.
builder.AddProject<Projects.Rada_Pipeline>("pipeline")
    .WithArgs("all", "--data", Path.Combine(repoRoot, "data"))
    .WithReference(rada)
    .WaitFor(rada)
    .WithExplicitStart();

// Read-only API over the pages the pipeline built, and the site that renders them.
var api = builder.AddProject<Projects.Rada_Api>("api")
    .WithReference(rada)
    .WaitFor(rada);

var web = builder.AddProject<Projects.Rada_Web>("web")
    .WithReference(api)
    .WaitFor(api)
    .WithExternalHttpEndpoints();

// The model's conclusions stay hidden until a gold set measures their quality (decision of 2026-10-31). The demo
// switch shows them: `aspire run --launch-profile demo`, or `aspire run -- --Demo true`.
if (builder.Configuration.GetValue("Demo", defaultValue: false))
{
    web.WithEnvironment("Site__ShowModelConclusions", "true");
}

builder.Build().Run();
