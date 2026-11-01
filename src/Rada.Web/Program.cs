using System.Text.Encodings.Web;
using System.Text.Unicode;
using Rada.Web;
using Rada.Web.Components;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// Outside Development, MapStaticAssets serves wwwroot only from a published output. Run from bin/ (as
// for benchmarks) it answers a browser's gzip request for app.css with an empty 200. The build's
// manifest fixes that; a published output has no such manifest, so there this does nothing.
builder.WebHost.UseStaticWebAssets();

// Static server-side rendering only: no circuits, no WebAssembly, no script. Every page is HTML
// rendered from the API's JSON.
builder.Services.AddRazorComponents();
// The default encoder writes every Cyrillic letter as an entity (&#x41F;): pages are Ukrainian, so
// that would make them several times larger. Markup characters (<, >, &, quotes) are still encoded.
// Razor components take the HtmlEncoder service as registered, so WebEncoderOptions would not reach them.
builder.Services.AddSingleton(HtmlEncoder.Create(UnicodeRanges.All));
builder.Services.AddMemoryCache();
builder.Services.AddSingleton(new SiteOptions(builder.Configuration.GetValue("Site:ShowModelConclusions", false)));
builder.Services.AddHttpClient<RadaApiClient>(http =>
    http.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? throw new InvalidOperationException("Api:BaseUrl is not set.")));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
}

// Pages that find nothing call NavigationManager.NotFound(); the not-found page explains what is
// missing from the path it was asked for.
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>();
app.MapDefaultEndpoints();

app.Run();

/// <summary>The entry point; public so that tests can host the site.</summary>
public partial class Program;
