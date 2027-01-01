using System.Data.Common;
using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Kenny.Tests.Jobs;

public sealed class ReviewNavigatorTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static ReviewDraft Valid(string title) => new() { Title = title, Date = "2024-03-01" };

    [Fact]
    public async Task Next_review_follows_the_queue_order_and_wraps_around_so_a_skipped_review_comes_back()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var first = await kenny.SeedReviewAsync(Valid("Erste"));
        var second = await kenny.SeedReviewAsync(Valid("Zweite"));
        var third = await kenny.SeedReviewAsync(Valid("Dritte"));
        await AddFailedAsync(kenny);

        var position = await kenny.Navigator.PositionAsync(second, Ct);

        Assert.Equal(new ReviewQueuePosition(2, 3, third, 1), position);
        Assert.Equal(second, await kenny.Navigator.NextAfterAsync(first, Ct));
        Assert.Equal(first, await kenny.Navigator.NextAfterAsync(third, Ct));
    }

    [Fact]
    public async Task Only_review_has_no_next_review()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var only = await kenny.SeedReviewAsync(Valid("Einzige"));

        Assert.Null(await kenny.Navigator.NextAfterAsync(only, Ct));
        Assert.Equal(new ReviewQueuePosition(1, 1, null, 0), await kenny.Navigator.PositionAsync(only, Ct));
    }

    [Fact]
    public async Task Skip_commits_the_latest_draft_even_if_incomplete_and_leaves_the_job_in_review()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var first = await kenny.SeedReviewAsync(Valid("Erste"));
        var second = await kenny.SeedReviewAsync(Valid("Zweite"));
        var draft = await kenny.Drafts.GetAsync(first, Ct);
        Assert.NotNull(draft);
        draft.Title = " ";

        var step = await kenny.Navigator.SkipAsync(first, draft, Ct);

        Assert.Equal(new ReviewQueueStep(ReviewQueueOutcome.Advanced, second), step);
        Assert.Equal(" ", (await kenny.Drafts.GetAsync(first, Ct))?.Title);
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(first, Ct))?.State);
    }

    [Fact]
    public async Task Accept_and_next_accepts_only_the_current_job_and_carries_on_after_its_place()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var first = await kenny.SeedReviewAsync(Valid("Erste"));
        var second = await kenny.SeedReviewAsync(Valid("Zweite"));
        var third = await kenny.SeedReviewAsync(Valid("Dritte"));
        var draft = await kenny.Drafts.GetAsync(second, Ct);
        Assert.NotNull(draft);
        draft.Title = "Zweite, geprüft";

        var step = await kenny.Navigator.AcceptAndNextAsync(second, draft, "erika", Ct);

        // The accepted job left the queue; the next one after its place is the third, not the skipped first.
        Assert.Equal(new ReviewQueueStep(ReviewQueueOutcome.Advanced, third), step);
        var accepted = await kenny.Store.GetAsync(second, Ct);
        Assert.Equal(JobState.Done, accepted?.State);
        Assert.Equal("erika", accepted?.ReviewedBy);
        Assert.Equal("Zweite, geprüft", (await kenny.Drafts.GetAsync(second, Ct))?.Title);
        // No auto-accept: the next reviews are only named, never accepted.
        foreach (var waiting in new[] { first, third })
        {
            var job = await kenny.Store.GetAsync(waiting, Ct);
            Assert.Equal(JobState.Review, job?.State);
            Assert.Null(job?.Reviewed);
        }
        Assert.Equal(first, await kenny.Navigator.NextAfterAsync(third, Ct));
    }

    [Fact]
    public async Task Authorized_acceptance_files_and_advances_without_deadlocking_the_job_link()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var first = await kenny.SeedReviewAsync(Valid("Synthetic first"));
        var second = await kenny.SeedReviewAsync(Valid("Synthetic second"));
        var draft = Assert.IsType<ReviewDraft>(await kenny.Drafts.GetAsync(first, Ct));

        var result = await kenny.Navigator.AcceptAndNextForAsync(
            first, draft, await kenny.TestUserAsync(), kenny.GetRequired<JobAccess>(), Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct);

        Assert.Equal(new ReviewQueueStep(ReviewQueueOutcome.Advanced, second), result);
        Assert.Equal(JobState.Done, (await kenny.Store.GetAsync(first, Ct))?.State);
        await using var db = kenny.Database();
        Assert.Single(await db.Set<DocumentJob>().Where(link => link.JobId == first).ToListAsync(Ct));
    }

    [Fact]
    public async Task Acceptance_rechecks_visibility_before_creating_vocabulary_or_filing()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var jobId = await kenny.SeedReviewAsync(Valid("Synthetic title"));
        var caller = await kenny.TestUserAsync();
        var documentId = Guid.NewGuid();
        await using (var setup = kenny.Database())
        {
            var other = new Account
            {
                Username = "other",
                NormalizedUsername = "OTHER",
                DisplayName = "Other",
                SecurityStamp = "other",
            };
            setup.Accounts.Add(other);
            await setup.SaveChangesAsync(Ct);
            setup.Documents.Add(new Document
            {
                Id = documentId,
                OwnerId = other.Id,
                Source = "scan",
                SourceItemId = jobId,
                HouseholdVisible = true,
                Title = "Synthetic document",
                ReviewedBy = "other",
                ReviewedAt = DateTimeOffset.UtcNow,
            });
            await setup.SaveChangesAsync(Ct);
        }
        var draft = Assert.IsType<ReviewDraft>(await kenny.Drafts.GetAsync(jobId, Ct));
        draft.Tags.Add("Synthetic new tag");
        var pause = new PauseSecondLock("FOR NO KEY UPDATE");
        var access = new JobAccess(new InterceptedFactory(kenny.GetRequired<DatabaseConnection>(), pause));
        var acceptance = kenny.Navigator.AcceptAndNextForAsync(jobId, draft, caller, access, Ct);
        try
        {
            await pause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await using var db = kenny.Database();
            await db.Documents.Where(document => document.Id == documentId)
                .ExecuteUpdateAsync(set => set.SetProperty(document => document.HouseholdVisible, false), Ct);
        }
        finally
        {
            pause.Resume.TrySetResult();
        }

        var result = await acceptance.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(ReviewQueueOutcome.Refused, result.Outcome);
        Assert.Equal(JobCommandResult.NotFound, result.Command);
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(jobId, Ct))?.State);
        await using var verify = kenny.Database();
        Assert.False(await verify.Set<DocumentTag>().AnyAsync(tag => tag.Name == "Synthetic new tag", Ct));
        Assert.Equal(1, await verify.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Acceptance_rechecks_the_account_before_filing()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var jobId = await kenny.SeedReviewAsync(Valid("Synthetic title"));
        var draft = Assert.IsType<ReviewDraft>(await kenny.Drafts.GetAsync(jobId, Ct));
        draft.Tags.Add("Synthetic new tag");
        var caller = await kenny.TestUserAsync();
        var pause = new PauseSecondLock("FROM accounts WHERE id");
        var access = new JobAccess(new InterceptedFactory(kenny.GetRequired<DatabaseConnection>(), pause));
        var acceptance = kenny.Navigator.AcceptAndNextForAsync(jobId, draft, caller, access, Ct);
        try
        {
            await pause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await using var db = kenny.Database();
            await db.Accounts.Where(account => account.Id == caller.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(account => account.SecurityStamp, "revoked"), Ct);
        }
        finally
        {
            pause.Resume.TrySetResult();
        }

        var result = await acceptance.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(ReviewQueueOutcome.Refused, result.Outcome);
        Assert.Equal(JobCommandResult.NotFound, result.Command);
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(jobId, Ct))?.State);
        await using var verify = kenny.Database();
        Assert.False(await verify.Set<DocumentTag>().AnyAsync(tag => tag.Name == "Synthetic new tag", Ct));
        Assert.Empty(await verify.Documents.ToListAsync(Ct));
    }

    [Fact]
    public async Task Authorized_acceptance_replays_a_committed_filing_without_creating_another_document()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var jobId = await kenny.SeedReviewAsync(Valid("Synthetic title"));
        var draft = Assert.IsType<ReviewDraft>(await kenny.Drafts.GetAsync(jobId, Ct));
        var job = Assert.IsType<Job>(await kenny.Store.GetAsync(jobId, Ct));
        var filed = await kenny.GetRequired<ReviewDocumentFiler>().FileAsync(job, draft, "tester", DateTimeOffset.UtcNow, Ct);

        var result = await kenny.Navigator.AcceptAndNextForAsync(
            jobId, draft, await kenny.TestUserAsync(), kenny.GetRequired<JobAccess>(), Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct);

        Assert.Equal(ReviewQueueOutcome.Finished, result.Outcome);
        Assert.Equal(filed.DocumentId, (await kenny.Store.GetAsync(jobId, Ct))?.DocumentId);
        await using var db = kenny.Database();
        Assert.Equal(1, await db.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Authorized_acceptance_failure_keeps_review_retryable()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var jobId = await kenny.SeedReviewAsync(Valid("Synthetic title"));
        var draft = Assert.IsType<ReviewDraft>(await kenny.Drafts.GetAsync(jobId, Ct));
        var caller = await kenny.TestUserAsync();
        var access = kenny.GetRequired<JobAccess>();
        kenny.Folders.Remove(jobId, JobFolders.EnhancedPage(1));

        var failed = await kenny.Navigator.AcceptAndNextForAsync(jobId, draft, caller, access, Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct);

        Assert.Equal(ReviewQueueOutcome.Refused, failed.Outcome);
        Assert.Equal(JobCommandResult.FilingFailed, failed.Command);
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(jobId, Ct))?.State);
        await kenny.Folders.WriteAsync(jobId, JobFolders.EnhancedPage(1), [4, 5, 6], Ct);
        var retried = await kenny.Navigator.AcceptAndNextForAsync(jobId, draft, caller, access, Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(ReviewQueueOutcome.Finished, retried.Outcome);
        await using var db = kenny.Database();
        Assert.Equal(1, await db.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Cancelling_acceptance_while_waiting_for_access_releases_locks_for_retry()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var jobId = await kenny.SeedReviewAsync(Valid("Synthetic title"));
        var draft = Assert.IsType<ReviewDraft>(await kenny.Drafts.GetAsync(jobId, Ct));
        var caller = await kenny.TestUserAsync();
        var pause = new PauseSecondLock("FOR NO KEY UPDATE");
        var access = new JobAccess(new InterceptedFactory(kenny.GetRequired<DatabaseConnection>(), pause));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var acceptance = kenny.Navigator.AcceptAndNextForAsync(jobId, draft, caller, access, cancellation.Token);
        try
        {
            await pause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acceptance);
        }
        finally
        {
            pause.Resume.TrySetResult();
        }

        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(jobId, Ct))?.State);
        var retried = await kenny.Navigator.AcceptAndNextForAsync(jobId, draft, caller, kenny.GetRequired<JobAccess>(), Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(ReviewQueueOutcome.Finished, retried.Outcome);
        await using var db = kenny.Database();
        Assert.Equal(1, await db.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Cancelling_after_document_commit_keeps_review_retryable_without_duplicate_filing()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var jobId = await kenny.SeedReviewAsync(Valid("Synthetic title"));
        var draft = Assert.IsType<ReviewDraft>(await kenny.Drafts.GetAsync(jobId, Ct));
        var caller = await kenny.TestUserAsync();
        var pause = new PauseJobSave();
        var access = new JobAccess(new InterceptedFactory(kenny.GetRequired<DatabaseConnection>(), pause));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var acceptance = kenny.Navigator.AcceptAndNextForAsync(jobId, draft, caller, access, cancellation.Token);
        Guid documentId;
        try
        {
            await pause.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            await using var db = kenny.Database();
            documentId = await db.Documents.Select(document => document.Id).SingleAsync(Ct);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acceptance);
        }
        finally
        {
            pause.Resume.TrySetResult();
        }
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(jobId, Ct))?.State);
        var retried = await kenny.Navigator.AcceptAndNextForAsync(jobId, draft, caller, kenny.GetRequired<JobAccess>(), Ct)
            .WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(ReviewQueueOutcome.Finished, retried.Outcome);
        Assert.Equal(documentId, (await kenny.Store.GetAsync(jobId, Ct))?.DocumentId);
        await using var verify = kenny.Database();
        Assert.Equal(1, await verify.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task Accept_and_next_on_the_last_review_finishes_the_queue()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var only = await kenny.SeedReviewAsync(Valid("Einzige"));
        var draft = await kenny.Drafts.GetAsync(only, Ct);
        Assert.NotNull(draft);

        var step = await kenny.Navigator.AcceptAndNextAsync(only, draft, "erika", Ct);

        Assert.Equal(ReviewQueueOutcome.Finished, step.Outcome);
        Assert.True(step.CanLeave);
        Assert.Equal(JobState.Done, (await kenny.Store.GetAsync(only, Ct))?.State);
    }

    [Fact]
    public async Task Validation_problem_blocks_accept_and_next_and_keeps_the_edits()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var first = await kenny.SeedReviewAsync(Valid("Erste"));
        await kenny.SeedReviewAsync(Valid("Zweite"));
        var draft = await kenny.Drafts.GetAsync(first, Ct);
        Assert.NotNull(draft);
        draft.Title = "";
        draft.Summary = "Neue Notiz";

        var step = await kenny.Navigator.AcceptAndNextAsync(first, draft, "erika", Ct);

        Assert.Equal(ReviewQueueOutcome.Invalid, step.Outcome);
        Assert.False(step.CanLeave);
        Assert.Null(step.NextId);
        Assert.Contains(step.Problems ?? [], p => p.Kind == DraftProblemKind.TitleMissing);
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(first, Ct))?.State);
        Assert.Equal("Neue Notiz", (await kenny.Drafts.GetAsync(first, Ct))?.Summary);
    }

    [Fact]
    public async Task Stale_revision_blocks_accept_and_next_and_skip_without_losing_either_version()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var first = await kenny.SeedReviewAsync(Valid("Erste"));
        await kenny.SeedReviewAsync(Valid("Zweite"));
        var stale = await kenny.Drafts.GetAsync(first, Ct);
        var newer = await kenny.Drafts.GetAsync(first, Ct);
        Assert.NotNull(stale);
        Assert.NotNull(newer);
        newer.Title = "Anderer Browser";
        Assert.Equal(DraftSaveStatus.Saved, (await kenny.Drafts.SaveAsync(first, newer, Ct)).Status);
        stale.Title = "Dieser Browser";

        var accept = await kenny.Navigator.AcceptAndNextAsync(first, stale, "erika", Ct);
        var skip = await kenny.Navigator.SkipAsync(first, stale, Ct);

        Assert.Equal(ReviewQueueOutcome.Conflict, accept.Outcome);
        Assert.Equal(ReviewQueueOutcome.Conflict, skip.Outcome);
        Assert.Null(skip.NextId);
        Assert.Equal("Dieser Browser", stale.Title);
        Assert.Equal("Anderer Browser", (await kenny.Drafts.GetAsync(first, Ct))?.Title);
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(first, Ct))?.State);
    }

    [Fact]
    public async Task Failed_save_blocks_accept_and_next_and_skip_and_keeps_the_edits()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var first = await kenny.SeedReviewAsync(Valid("Erste"));
        await kenny.SeedReviewAsync(Valid("Zweite"));
        var draft = await kenny.Drafts.GetAsync(first, Ct);
        Assert.NotNull(draft);
        // A folder where the draft file belongs makes every write fail.
        kenny.Folders.Remove(first, JobFolders.ReviewDraft);
        Directory.CreateDirectory(kenny.Folders.File(first, JobFolders.ReviewDraft));
        draft.Revision = 0;
        draft.Title = "Ungespeichert";

        var accept = await kenny.Navigator.AcceptAndNextAsync(first, draft, "erika", Ct);
        var skip = await kenny.Navigator.SkipAsync(first, draft, Ct);

        Assert.Equal(ReviewQueueOutcome.SaveFailed, accept.Outcome);
        Assert.Equal(ReviewQueueOutcome.SaveFailed, skip.Outcome);
        Assert.Equal("Ungespeichert", draft.Title);
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(first, Ct))?.State);
    }

    [Fact]
    public async Task Preload_reads_the_next_review_without_accepting_it_and_refresh_follows_other_browsers()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var first = await kenny.SeedReviewAsync(Valid("Erste"));
        var second = await kenny.SeedReviewAsync(Valid("Zweite"), mistralText: "Synthetischer Text");

        var preloaded = await kenny.Navigator.PreloadNextAsync(first, Ct);

        Assert.NotNull(preloaded);
        Assert.Equal(second, preloaded.Job.Id);
        Assert.Equal("Zweite", preloaded.Draft.Title);
        Assert.Equal("Synthetischer Text", preloaded.MistralText);
        Assert.Equal(DraftSaveStatus.Saved, preloaded.DraftStatus);
        Assert.Equal(JobState.Review, (await kenny.Store.GetAsync(second, Ct))?.State);
        Assert.Same(preloaded.Draft, (await kenny.Navigator.RefreshAsync(preloaded, Ct))?.Draft);

        var elsewhere = await kenny.Drafts.GetAsync(second, Ct);
        Assert.NotNull(elsewhere);
        elsewhere.Title = "Anderswo geändert";
        await kenny.Drafts.SaveAsync(second, elsewhere, Ct);
        Assert.Equal("Anderswo geändert", (await kenny.Navigator.RefreshAsync(preloaded, Ct))?.Draft.Title);

        Assert.Equal(JobCommandResult.Accepted, await kenny.Runner.AcceptAsync(second, "max", Ct));
        Assert.Null(await kenny.Navigator.RefreshAsync(preloaded, Ct));
    }

    [Fact]
    public async Task Preload_without_a_next_review_is_empty()
    {
        await using var kenny = new JobHarness();
        await kenny.PrepareAsync();
        var only = await kenny.SeedReviewAsync(Valid("Einzige"));

        Assert.Null(await kenny.Navigator.PreloadNextAsync(only, Ct));
    }

    sealed class PauseSecondLock(string sqlFragment) : DbCommandInterceptor
    {
        int _locks;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(sqlFragment, StringComparison.Ordinal)
                && Interlocked.Increment(ref _locks) == 2)
            {
                Entered.TrySetResult();
                await Resume.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    sealed class PauseJobSave : SaveChangesInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<Job>().Any(entry => entry.State == EntityState.Modified) == true)
            {
                Entered.TrySetResult();
                await Resume.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    sealed class InterceptedFactory(DatabaseConnection connection, IInterceptor interceptor) : IDbContextFactory<KennyDb>
    {
        public KennyDb CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<KennyDb>();
            KennyDb.Configure(builder, connection.ConnectionString);
            builder.AddInterceptors(interceptor);
            return new KennyDb(builder.Options);
        }
    }

    static Task<Job> AddFailedAsync(JobHarness kenny) =>
        kenny.Store.AddAsync(new Job
        {
            Id = JobFolders.NewId(),
            User = "tester",
            Scanner = JobHarness.ScannerName,
            Preset = JobHarness.PageByPage,
            State = JobState.Failed,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        }, Ct);
}
