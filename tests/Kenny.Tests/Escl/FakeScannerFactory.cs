using Kenny.FakeScanner;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Escl;

/// <summary>The fake eSCL scanner in memory, with profile settings from the test.</summary>
public sealed class FakeScannerFactory(IReadOnlyDictionary<string, string?>? settings = null) : WebApplicationFactory<FakeScannerProfile>
{
    readonly TaskCompletionSource _firstPageRequest = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HttpMessageHandler CreateHandler() => new PageRequestHandler(Server.CreateHandler(), _firstPageRequest);

    /// <summary>Waits for the worker to use the accepted scan job address to request its first page.</summary>
    public Task WaitForFirstPageRequestAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _firstPageRequest.Task.WaitAsync(timeout, cancellationToken);

    /// <summary>Releases one delayed response on the scanner's current job.</summary>
    public async Task ReleasePageAsync(CancellationToken cancellationToken)
    {
        await WaitForFirstPageRequestAsync(TimeSpan.FromSeconds(10), cancellationToken);
        var jobs = Services.GetRequiredService<FakeJobs>();
        Assert.Single(jobs.All, job => job.State == "Processing").ReadyAt = DateTimeOffset.MinValue;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
            builder.UseSetting($"{FakeScannerProfile.Section}:{key}", value);
    }

    sealed class PageRequestHandler(HttpMessageHandler inner, TaskCompletionSource firstPageRequest) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get
                && request.RequestUri?.AbsolutePath.EndsWith("/NextDocument", StringComparison.Ordinal) == true)
                firstPageRequest.TrySetResult();
            return base.SendAsync(request, cancellationToken);
        }
    }
}
