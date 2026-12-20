using System.Net;
using Kenny.Core.Jobs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kenny.Tests.Web;

public sealed class InboxTests
{
    static readonly Dictionary<string, string?> Settings = new()
    {
        ["Kenny:Paperless:Url"] = "http://paperless-dev-webserver-1:8000",
        ["Kenny:Ocr:TestDocumentsOnly"] = "true",
    };

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Inbox_pages_separate_ready_recovery_working_and_history_and_surface_global_navigation()
    {
        await using var app = new KennyWebFactory(Settings);
        var ready = await AddAsync(app, JobState.Review);
        var failed = await AddAsync(app, JobState.Failed);
        var processing = await AddAsync(app, JobState.Processing);
        var done = await AddAsync(app, JobState.Done);
        using var client = app.CreateClient();

        var needsYou = await client.GetStringAsync(new Uri("/inbox/needs-you", UriKind.Relative), Ct);
        var working = await client.GetStringAsync(new Uri("/inbox/working", UriKind.Relative), Ct);
        var history = await client.GetStringAsync(new Uri("/inbox/history", UriKind.Relative), Ct);

        Assert.Contains("aria-label=\"Kenny\"", needsYou, StringComparison.Ordinal);
        Assert.Contains("href=\"inbox/needs-you\"", needsYou, StringComparison.Ordinal);
        Assert.Contains("href=\"inbox/working\"", needsYou, StringComparison.Ordinal);
        Assert.Contains("href=\"continue\"", needsYou, StringComparison.Ordinal);
        Assert.Contains("href=\"inbox/history\"", needsYou, StringComparison.Ordinal);
        Assert.Contains($"jobs/{ready.Id}", needsYou, StringComparison.Ordinal);
        Assert.Contains($"jobs/{failed.Id}", needsYou, StringComparison.Ordinal);
        Assert.DoesNotContain($"jobs/{processing.Id}", needsYou, StringComparison.Ordinal);
        Assert.Contains("Ready for review", needsYou, StringComparison.Ordinal);
        Assert.Contains("Needs recovery", needsYou, StringComparison.Ordinal);
        Assert.Contains($"jobs/{processing.Id}", working, StringComparison.Ordinal);
        Assert.Contains($"jobs/{done.Id}", history, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Continue_resumes_the_oldest_ready_job_without_a_browser_returning_to_the_list()
    {
        await using var app = new KennyWebFactory(Settings);
        var now = DateTimeOffset.UtcNow;
        var first = await AddAsync(app, JobState.Review, now.AddMinutes(-2));
        await AddAsync(app, JobState.Review, now);
        await AddAsync(app, JobState.Processing, now.AddMinutes(-5));
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/continue", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/jobs/{first.Id}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Continue_returns_to_needs_you_when_no_review_job_is_ready()
    {
        await using var app = new KennyWebFactory(Settings);
        await AddAsync(app, JobState.Processing);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(new Uri("/continue", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/inbox/needs-you", response.Headers.Location?.OriginalString);
    }

    static Task<Job> AddAsync(KennyWebFactory app, JobState state, DateTimeOffset? created = null)
    {
        var time = created ?? DateTimeOffset.UtcNow;
        return app.Services.GetRequiredService<JobStore>().AddAsync(new Job
        {
            Id = JobFolders.NewId(),
            User = "tester",
            Scanner = "Synthetic scanner",
            Preset = "page-by-page",
            State = state,
            Created = time,
            Updated = time,
            Reviewed = state == JobState.Done ? time : null,
        }, Ct);
    }
}
