using Kenny.Core;
using Kenny.Core.Configuration;
using Kenny.Web.Components;
using Kenny.Web.Endpoints;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Development: an optional, Git-ignored appsettings.Local.json holds this machine's settings, such as the path to the
// owner's real context.json. It goes right after appsettings.Development.json, so environment variables and the
// command line still override it.
if (builder.Environment.IsDevelopment())
{
    var sources = builder.Configuration.Sources;
    var after = sources.ToList().FindLastIndex(s => s is JsonConfigurationSource { Path: { } path } && path.StartsWith("appsettings", StringComparison.Ordinal));
    sources.Insert(after + 1, new JsonConfigurationSource
    {
        Path = "appsettings.Local.json",
        Optional = true,
        ReloadOnChange = true,
        FileProvider = builder.Environment.ContentRootFileProvider,
    });
}

// Configuration: kenny refuses to start with settings that break the owner's rules (docs/design.md, decision 18).
builder.Services.AddSingleton<IValidateOptions<KennyOptions>, KennyOptionsValidator>();
builder.Services.AddOptions<KennyOptions>()
    .Bind(builder.Configuration.GetSection(KennyOptions.Section))
    .ValidateOnStart();

builder.Services.AddKennyCore();

// Relative job and context paths (as in appsettings.Development.json) are relative to the project, not to the working
// directory; a leading ~/ is the home folder.
builder.Services.PostConfigure<KennyOptions>(options =>
{
    options.Jobs.Folder = Path.GetFullPath(HomePath.Expand(options.Jobs.Folder), builder.Environment.ContentRootPath);
    options.Jobs.Database = Path.GetFullPath(HomePath.Expand(options.Jobs.Database), builder.Environment.ContentRootPath);
    options.Context.File = Path.GetFullPath(HomePath.Expand(options.Context.File), builder.Environment.ContentRootPath);
});

builder.Services.AddHealthChecks();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// TLS ends at the DSM reverse proxy. The container port is bound to 127.0.0.1 on the NAS,
// so only the proxy can reach it and its forwarded headers are trusted.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapHealthChecks("/healthz");
app.MapJobEndpoints();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

await app.RunAsync().ConfigureAwait(false);
