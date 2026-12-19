using Kenny.Core;
using Kenny.Core.Configuration;
using Kenny.Web.Components;
using Kenny.Web.Endpoints;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Configuration: kenny refuses to start with settings that break the owner's rules (docs/design.md, decision 18).
builder.Services.AddSingleton<IValidateOptions<KennyOptions>, KennyOptionsValidator>();
builder.Services.AddOptions<KennyOptions>()
    .Bind(builder.Configuration.GetSection(KennyOptions.Section))
    .ValidateOnStart();

builder.Services.AddKennyCore();

// Relative job and context paths (as in appsettings.Development.json) are relative to the project, not to the working directory.
builder.Services.PostConfigure<KennyOptions>(options =>
{
    options.Jobs.Folder = Path.GetFullPath(options.Jobs.Folder, builder.Environment.ContentRootPath);
    options.Jobs.Database = Path.GetFullPath(options.Jobs.Database, builder.Environment.ContentRootPath);
    options.Context.File = Path.GetFullPath(options.Context.File, builder.Environment.ContentRootPath);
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
