using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Jobs;

public sealed class JobFoldersTests : IDisposable
{
    readonly TempFolder _temp = new();
    readonly JobFolders _folders;

    public JobFoldersTests()
    {
        var options = new KennyOptions();
        options.Jobs.Folder = Path.Combine(_temp.Path, "jobs");
        _folders = new JobFolders(Options.Create(options));
        _folders.EnsureRoot();
    }

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("../etc")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("")]
    public void Ids_that_kenny_does_not_create_are_refused(string id) =>
        Assert.Throws<ArgumentException>(() => _folders.Create(id));

    [Fact]
    public void Job_folders_are_private()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes only.");
        if (OperatingSystem.IsWindows())
            return; // Tells the analyser what SkipWhen already ensures.
        var id = JobFolders.NewId();

        _folders.Create(id);

        var mode = File.GetUnixFileMode(Path.Combine(_folders.Root, id));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, mode);
    }

    [Fact]
    public async Task Pages_are_listed_in_page_order_and_replaced_in_place()
    {
        var id = JobFolders.NewId();
        _folders.Create(id);

        for (var page = 1; page <= 10; page++)
            await _folders.WritePageAsync(id, page, [(byte)page], "image/jpeg", Ct);
        await _folders.WritePageAsync(id, 10, [42], "application/pdf", Ct);

        var pages = _folders.Pages(id);
        Assert.Equal(10, pages.Count);
        Assert.Equal("page-010.pdf", Path.GetFileName(pages[^1]));
        Assert.Equal([42], await File.ReadAllBytesAsync(pages[^1], Ct));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_folders.Root, id), ".tmp-*"));
    }

    [Fact]
    public async Task Original_pdf_flush_failure_is_reported_and_retry_flushes_its_parent_directories()
    {
        var id = JobFolders.NewId();
        _folders.Create(id);
        var options = new KennyOptions();
        options.Jobs.Folder = _folders.Root;
        var flushed = new List<string>();
        var folders = new JobFolders(Options.Create(options))
        {
            FlushDirectory = directory =>
            {
                flushed.Add(directory);
                throw new IOException("Synthetic directory flush failure.");
            },
        };
        var bytes = "synthetic PDF"u8.ToArray();

        await Assert.ThrowsAsync<IOException>(() => folders.WriteAsync(id, JobFolders.OriginalPdf, bytes, Ct));
        Assert.Equal(Path.Combine(_folders.Root, id), Assert.Single(flushed));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_folders.Root, id), ".tmp-*"));

        flushed.Clear();
        var restarted = new JobFolders(Options.Create(options)) { FlushDirectory = flushed.Add };
        await restarted.WriteAsync(id, JobFolders.OriginalPdf, bytes, Ct);
        Assert.Equal(Path.Combine(_folders.Root, id), flushed[0]);
        Assert.Equal(_folders.Root, flushed[1]);
        Assert.Equal(Path.GetPathRoot(_folders.Root), flushed[^1]);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(restarted.File(id, JobFolders.OriginalPdf), Ct));
    }

    [Theory]
    [InlineData("image/jpeg", 1)]
    [InlineData("image/jpeg", 2)]
    [InlineData("image/jpeg", 3)]
    [InlineData("image/jpeg", 4)]
    [InlineData("image/png", 1)]
    [InlineData("image/png", 2)]
    [InlineData("image/png", 3)]
    [InlineData("image/png", 4)]
    public async Task Interrupted_rescan_is_recovered_before_pages_are_listed_or_temporary_files_removed(string contentType, int failAt)
    {
        var id = JobFolders.NewId();
        _folders.Create(id);
        await _folders.WritePageAsync(id, 1, [1], "image/jpeg", Ct);
        var folder = Path.Combine(_folders.Root, id);
        var options = new KennyOptions();
        options.Jobs.Folder = _folders.Root;
        var flushes = 0;
        var interrupted = new JobFolders(Options.Create(options))
        {
            FlushDirectory = directory =>
            {
                if (directory == folder && ++flushes == failAt)
                    throw new IOException("Synthetic directory flush failure.");
            },
        };

        await Assert.ThrowsAsync<IOException>(() => interrupted.WritePageAsync(id, 1, [2], contentType, Ct));

        var restarted = new JobFolders(Options.Create(options));
        restarted.RemoveTemporaryFiles(id);
        var page = Assert.Single(restarted.Pages(id));
        Assert.Equal(contentType == "image/png" ? "page-001.png" : "page-001.jpg", Path.GetFileName(page));
        Assert.Equal([2], await File.ReadAllBytesAsync(page, Ct));
        Assert.Empty(Directory.EnumerateFiles(folder, ".tmp-*"));
        Assert.False(File.Exists(Path.Combine(folder, ".page-pending")));
    }

    [Fact]
    public async Task Cancelled_page_write_does_not_replace_the_existing_page()
    {
        var id = JobFolders.NewId();
        _folders.Create(id);
        await _folders.WritePageAsync(id, 1, [1], "image/jpeg", Ct);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _folders.WritePageAsync(id, 1, [2], "image/png", cancellation.Token));

        var page = Assert.Single(_folders.Pages(id));
        Assert.Equal([1], await File.ReadAllBytesAsync(page, Ct));
    }

    [Fact]
    public async Task Failed_rescan_publication_keeps_the_old_page_until_recovery_succeeds()
    {
        var id = JobFolders.NewId();
        _folders.Create(id);
        await _folders.WritePageAsync(id, 1, [1], "image/jpeg", Ct);
        var folder = Path.Combine(_folders.Root, id);
        var obstruction = Path.Combine(folder, "page-001.png");
        Directory.CreateDirectory(obstruction);

        await Assert.ThrowsAsync<IOException>(() => _folders.WritePageAsync(id, 1, [2], "image/png", Ct));
        Assert.Equal([1], await File.ReadAllBytesAsync(Path.Combine(folder, "page-001.jpg"), Ct));
        Directory.Delete(obstruction);

        var page = Assert.Single(_folders.Pages(id));
        Assert.Equal("page-001.png", Path.GetFileName(page));
        Assert.Equal([2], await File.ReadAllBytesAsync(page, Ct));
    }

    [Fact]
    public async Task Invalid_pending_page_record_blocks_cleanup_without_deleting_staged_data()
    {
        var id = JobFolders.NewId();
        _folders.Create(id);
        var folder = Path.Combine(_folders.Root, id);
        var staged = Path.Combine(folder, ".tmp-staged");
        await File.WriteAllBytesAsync(staged, [1], Ct);
        await File.WriteAllTextAsync(Path.Combine(folder, ".page-pending"), "../outside\n.tmp-staged", Ct);

        Assert.Throws<InvalidDataException>(() => _folders.RemoveTemporaryFiles(id));
        Assert.Equal([1], await File.ReadAllBytesAsync(staged, Ct));
    }

    public void Dispose() => _temp.Dispose();
}
