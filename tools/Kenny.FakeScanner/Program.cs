using Kenny.FakeScanner;
using Microsoft.Extensions.Options;

// A simulated eSCL scanner for tests and local runs (docs/design.md, "Tests").
// Capabilities and status so far; scan jobs follow with the scan pipeline.
var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<FakeScannerProfile>(builder.Configuration.GetSection(FakeScannerProfile.Section));

var app = builder.Build();

const string Xml = "text/xml";

app.MapGet("/eSCL/ScannerCapabilities", (IOptionsSnapshot<FakeScannerProfile> profile) =>
    Results.Content(EsclDocuments.Capabilities(profile.Value), Xml));

app.MapGet("/eSCL/ScannerStatus", (IOptionsSnapshot<FakeScannerProfile> profile) =>
    Results.Content(EsclDocuments.Status(profile.Value), Xml));

app.MapGet("/", () => "kenny fake eSCL scanner. Try /eSCL/ScannerCapabilities.");

await app.RunAsync().ConfigureAwait(false);
