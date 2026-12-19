using Kenny.FakeScanner;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kenny.Tests.Escl;

/// <summary>The fake eSCL scanner in memory, with profile settings from the test.</summary>
public sealed class FakeScannerFactory(IReadOnlyDictionary<string, string?>? settings = null) : WebApplicationFactory<FakeScannerProfile>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
            builder.UseSetting($"{FakeScannerProfile.Section}:{key}", value);
    }
}
