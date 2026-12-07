using Rada.Api;
using Rada.Data;
using Rada.Data.Pages;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
// Short read queries only: JIT compilation costs more than it saves, and a misestimated row count
// (a deputy's votes) is enough to trigger it.
builder.AddNpgsqlDataSource("rada", configureDataSourceBuilder: dataSource => dataSource.ConnectionStringBuilder.Options = "-c jit=off");
builder.Services.AddRadaDbContext();
builder.Services.AddSingleton<PagesStore>();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapDefaultEndpoints();
app.MapRadaApi();

app.Run();

/// <summary>The entry point; public so that tests can host the API.</summary>
public partial class Program;
