using System.Text.RegularExpressions;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Transfer;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Jobs;

/// <summary>
/// The private folder of each job. Folders get mode 700; files are written to a temporary name and renamed,
/// so a crash never leaves a half-written page. The page files are the record of which pages exist.
/// </summary>
public sealed partial class JobFolders(IOptions<KennyOptions> options)
{
    const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    const string PendingPage = ".page-pending";
    static readonly Lock s_pageWrites = new();

    public string Root => Path.GetFullPath(options.Value.Jobs.Folder);

    internal Action<string> FlushDirectory { get; set; } = DirectoryFlush.FlushDurably;

    public void EnsureRoot() => CreatePrivate(Root);

    public void Create(string jobId) => CreatePrivate(PathOf(jobId));

    /// <summary>Writes page <paramref name="number"/> (from 1), replacing an existing page with that number.</summary>
    public async Task WritePageAsync(string jobId, int number, byte[] data, string? contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        var folder = PathOf(jobId);
        var target = Path.Combine(folder, $"page-{number:000}{Extension(contentType)}");
        var temp = Path.Combine(folder, $".tmp-{Guid.NewGuid():N}");
        var journaled = false;
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await output.WriteAsync(data, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                output.Flush(flushToDisk: true);
            }
            lock (s_pageWrites)
            {
                RecoverPendingPage(folder);
                cancellationToken.ThrowIfCancellationRequested();
                var journalTemp = Path.Combine(folder, $".tmp-{Guid.NewGuid():N}");
                try
                {
                    System.IO.File.WriteAllText(journalTemp, $"{Path.GetFileName(target)}\n{Path.GetFileName(temp)}");
                    using (var handle = System.IO.File.OpenHandle(journalTemp, FileMode.Open, FileAccess.ReadWrite))
                        RandomAccess.FlushToDisk(handle);
                    System.IO.File.Move(journalTemp, Path.Combine(folder, PendingPage));
                    journaled = true;
                    RecoverPendingPage(folder);
                }
                finally
                {
                    System.IO.File.Delete(journalTemp);
                }
            }
        }
        finally
        {
            if (!journaled)
                System.IO.File.Delete(temp);
        }
    }

    /// <summary>The page files of a job in page order.</summary>
    public IReadOnlyList<string> Pages(string jobId)
    {
        var folder = PathOf(jobId);
        lock (s_pageWrites)
        {
            if (!Directory.Exists(folder))
                return [];
            RecoverPendingPage(folder);
            return PageFiles(folder).OrderBy(PageNumber).ToList();
        }
    }

    /// <summary>The file of page <paramref name="number"/>, or null.</summary>
    public string? Page(string jobId, int number) => Pages(jobId).FirstOrDefault(f => PageNumber(f) == number);

    /// <summary>Previews follow committed source files, not processing timestamps.</summary>
    public IReadOnlyList<CapturedPage> CapturedPages(string jobId) =>
        Pages(jobId).Select(file => new CapturedPage(PageNumber(file), System.IO.File.GetLastWriteTimeUtc(file).Ticks,
            IsPageImage(file))).ToList();

    internal static bool IsPageImage(string file) => Path.GetExtension(file) is ".jpg" or ".png";

    /// <summary>Committed source pages (including scanner PDFs) and drafts protect a job from expiry.</summary>
    internal bool HasCapturedWork(string jobId)
    {
        try
        {
            return Pages(jobId).Count > 0 || System.IO.File.Exists(File(jobId, ReviewDraft));
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    /// <summary>A file of the job other than a scanned page, such as <see cref="DocumentPdf"/> or an enhanced page.</summary>
    public string File(string jobId, string name)
    {
        if (!FileName().IsMatch(name))
            throw new ArgumentException("Not a job file name.", nameof(name));
        return Path.Combine(PathOf(jobId), name);
    }

    public bool Exists(string jobId, string name) => System.IO.File.Exists(File(jobId, name));

    /// <summary>Writes a job file by temporary file and rename.</summary>
    public async Task WriteAsync(string jobId, string name, byte[] data, CancellationToken cancellationToken)
    {
        await using var stream = new MemoryStream(data, writable: false);
        await WriteStreamAsync(jobId, name, stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes a job file from a stream by temporary file and rename.</summary>
    public Task WriteStreamAsync(string jobId, string name, Stream source, CancellationToken cancellationToken) =>
        WriteToAsync(File(jobId, name), source, name == OriginalPdf, cancellationToken);

    /// <summary>Writes any file for which <see cref="IsJobFile"/> holds, including a scanned page.</summary>
    internal Task RestoreAsync(string jobId, string name, Stream source, CancellationToken cancellationToken) =>
        WriteToAsync(PathOf(jobId, name), source, durable: false, cancellationToken);

    async Task WriteToAsync(string target, Stream source, bool durable, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(target) ?? throw new ArgumentException("A job file is inside a folder.", nameof(target));
        CreatePrivate(folder);
        var temp = Path.Combine(folder, $".tmp-{Guid.NewGuid():N}");
        try
        {
            await using var output = System.IO.File.Create(temp);
            await source.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (durable)
            {
                cancellationToken.ThrowIfCancellationRequested();
                output.Flush(flushToDisk: true);
            }
            output.Close();
            System.IO.File.Move(temp, target, overwrite: true);
            if (durable)
                FlushAncestors(folder);
        }
        finally
        {
            if (System.IO.File.Exists(temp))
                System.IO.File.Delete(temp);
        }
    }

    /// <summary>A text file of the job, or null when it does not exist.</summary>
    public async Task<string?> ReadTextAsync(string jobId, string name, CancellationToken cancellationToken) =>
        Exists(jobId, name) ? await System.IO.File.ReadAllTextAsync(File(jobId, name), cancellationToken).ConfigureAwait(false) : null;

    public Task WriteTextAsync(string jobId, string name, string text, CancellationToken cancellationToken) =>
        WriteAsync(jobId, name, System.Text.Encoding.UTF8.GetBytes(text), cancellationToken);

    /// <summary>Moves a finished file (written under a temporary name by a tool) into place.</summary>
    public void MoveInto(string jobId, string source, string name)
    {
        var target = File(jobId, name);
        CreatePrivate(Path.GetDirectoryName(target) ?? PathOf(jobId));
        System.IO.File.Move(source, target, overwrite: true);
    }

    /// <summary>A temporary path inside the job folder, for tools that write their own output.</summary>
    public string TemporaryFile(string jobId, string extension) => Path.Combine(PathOf(jobId), $".tmp-{Guid.NewGuid():N}{extension}");

    /// <summary>A private temporary directory inside the job folder for scanner tools that write one file per page.</summary>
    public string TemporaryDirectory(string jobId)
    {
        var path = Path.Combine(PathOf(jobId), $".tmp-{Guid.NewGuid():N}");
        CreatePrivate(path);
        return path;
    }

    /// <summary>Removes the products of processing, so it can run again from the scanned pages.</summary>
    public void DeleteProcessingFiles(string jobId, bool preserveIntake = false)
    {
        var folder = PathOf(jobId);
        var names = preserveIntake
            ? new[] { DocumentPdf, TesseractText, TesseractPagesJson, MistralText, MistralPagesJson, AiReply, AiTagReply, ReviewDraft }
            : new[] { PagesJson, DocumentPdf, TesseractText, TesseractPagesJson, MistralText, MistralPagesJson, EmbeddedText, EmbeddedPagesJson, AiReply, AiTagReply, ReviewDraft };
        foreach (var name in names)
        {
            var file = Path.Combine(folder, name);
            if (System.IO.File.Exists(file))
                System.IO.File.Delete(file);
        }
        var enhanced = Path.Combine(folder, EnhancedFolder);
        if (!preserveIntake && Directory.Exists(enhanced))
            Directory.Delete(enhanced, recursive: true);
    }

    public const string EnhancedFolder = "enhanced";
    public const string PagesJson = "pages.json";
    public const string DocumentPdf = "document.pdf";
    public const string OriginalPdf = "original.pdf";
    public const string TesseractText = "ocr-tesseract.txt";
    public const string TesseractPagesJson = "ocr-tesseract-pages.json";
    public const string MistralText = "ocr-mistral.txt";
    public const string MistralPagesJson = "ocr-mistral-pages.json";
    public const string EmbeddedText = "ocr-embedded.txt";
    public const string EmbeddedPagesJson = "ocr-embedded-pages.json";

    /// <summary>The validated metadata proposal as the model returned it (German keys); stays in the job folder only.</summary>
    public const string AiReply = "ai-reply.json";

    /// <summary>The separate tag verdicts; private model content stays in the job folder only.</summary>
    public const string AiTagReply = "ai-tags-reply.json";

    /// <summary>The values set in the review (<see cref="Jobs.ReviewDraft"/>); stays in the job folder only.</summary>
    public const string ReviewDraft = "review.json";

    /// <summary>Private original used while an external import item is being enriched.</summary>
    public const string ImportOriginal = "import-original.bin";
    /// <summary>Digest that ties private enrichment work to the verified source original.</summary>
    public const string ImportSourceDigest = "import-source.sha256";
    /// <summary>Non-content OCR outcome used to avoid repeating an uncertain provider request.</summary>
    public const string ImportMistralState = "ocr-mistral-state.txt";

    /// <summary>Deletes one job file if it exists.</summary>
    public void Remove(string jobId, string name)
    {
        var file = File(jobId, name);
        if (System.IO.File.Exists(file))
            System.IO.File.Delete(file);
    }

    public static string EnhancedPage(int number) => $"{EnhancedFolder}/page-{number:000}.jpg";

    public void Delete(string jobId)
    {
        var folder = PathOf(jobId);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    /// <summary>
    /// Deletes a job folder for the garbage collection. It refuses a folder that is, or contains, a symbolic link,
    /// so a link never leads the deletion outside the jobs folder. A missing folder counts as deleted.
    /// </summary>
    internal void DeleteChecked(string jobId)
    {
        var folder = PathOf(jobId);
        StoragePathSafety.CheckAncestors(folder);
        try
        {
            StoragePathSafety.CheckDirectoryTree(folder);
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException
            && !Directory.Exists(folder))
        {
            return;
        }
    }

    /// <summary>
    /// The finished files of a job, by their name relative to its folder and with <c>/</c> as separator. Leaves out
    /// temporary files and anything Kenny did not write, such as the index folders a NAS adds. A link fails the call.
    /// </summary>
    internal IReadOnlyList<string> Files(string jobId)
    {
        var folder = PathOf(jobId);
        lock (s_pageWrites)
        {
            if (!Directory.Exists(folder))
                return [];
            StoragePathSafety.CheckDirectoryTree(folder);
            RecoverPendingPage(folder);
            var enhanced = Path.Combine(folder, EnhancedFolder);
            return Directory.EnumerateFiles(folder).Select(file => Path.GetFileName(file))
                .Concat(Directory.Exists(enhanced)
                    ? Directory.EnumerateFiles(enhanced).Select(file => $"{EnhancedFolder}/{Path.GetFileName(file)}") : [])
                .Where(IsJobFile).Order(StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>Inspects committed source pages without recovering or changing a pending page publication.</summary>
    internal (IReadOnlyList<int> PageNumbers, bool PendingPublication) InspectPages(string jobId)
    {
        var folder = PathOf(jobId);
        StoragePathSafety.CheckAncestors(folder);
        lock (s_pageWrites)
        {
            FileAttributes attributes;
            try
            {
                attributes = System.IO.File.GetAttributes(folder);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return ([], false);
            }
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException("Job storage requires a directory, not a symbolic link.");
            StoragePathSafety.CheckDirectoryTree(folder);
            if (System.IO.File.Exists(Path.Combine(folder, PendingPage)))
                return ([], true);
            return (PageFiles(folder).Select(PageNumber).Distinct().Order().ToArray(), false);
        }
    }

    /// <summary>Lists hash-shaped job folders without recovering pages or following links.</summary>
    internal IReadOnlyList<string> StoredJobIds()
    {
        var root = Root;
        StoragePathSafety.CheckAncestors(root);
        FileAttributes rootAttributes;
        try
        {
            rootAttributes = System.IO.File.GetAttributes(root);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
        if ((rootAttributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            throw new IOException("Job storage requires a directory, not a symbolic link.");

        var ids = new List<string>();
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var id = Path.GetFileName(folder);
            if (!IsValidId(id))
                continue;
            if ((System.IO.File.GetAttributes(folder) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException("Job storage requires directories, not symbolic links.");
            ids.Add(id);
        }
        return ids;
    }

    internal void FlushIntakeFiles(string jobId, CancellationToken cancellationToken)
    {
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in Files(jobId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = PathOf(jobId, name);
            using var handle = System.IO.File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            RandomAccess.FlushToDisk(handle);
            for (var directory = Path.GetDirectoryName(path); directory is not null && directories.Add(directory);
                directory = Path.GetDirectoryName(directory))
            {
            }
        }
        foreach (var directory in directories.OrderByDescending(path => path.Length))
        {
            cancellationToken.ThrowIfCancellationRequested();
            FlushDirectory(directory);
        }
    }

    /// <summary>Whether <paramref name="name"/> is a scanned page or another file Kenny keeps with a job.</summary>
    internal static bool IsJobFile(string name) => FileName().IsMatch(name) || PageName().IsMatch(name);

    /// <summary>The path of a file for which <see cref="IsJobFile"/> holds.</summary>
    internal string PathOf(string jobId, string name) => IsJobFile(name)
        ? Path.Combine(PathOf(jobId), name) : throw new ArgumentException("Not a job file name.", nameof(name));

    /// <summary>Removes leftovers of writes that a crash interrupted.</summary>
    public void RemoveTemporaryFiles(string jobId)
    {
        var folder = PathOf(jobId);
        lock (s_pageWrites)
        {
            if (!Directory.Exists(folder))
                return;
            RecoverPendingPage(folder);
            foreach (var temp in Directory.EnumerateFiles(folder, ".tmp-*", SearchOption.AllDirectories))
                System.IO.File.Delete(temp);
        }
    }

    void RecoverPendingPage(string folder)
    {
        var journal = Path.Combine(folder, PendingPage);
        if (!System.IO.File.Exists(journal))
            return;
        if (new FileInfo(journal).Length > 256)
            throw new InvalidDataException("A pending page record is invalid.");
        var names = System.IO.File.ReadAllLines(journal);
        if (names.Length != 2 || !PageName().IsMatch(names[0]) || !TemporaryName().IsMatch(names[1]))
            throw new InvalidDataException("A pending page record is invalid.");
        var target = Path.Combine(folder, names[0]);
        var staged = Path.Combine(folder, names[1]);
        var publication = Path.Combine(folder, $".tmp-{Guid.NewGuid():N}");
        try
        {
            // Keep the staged bytes until the journal's removal is durable, so recovery can repeat publication.
            FlushAncestors(folder);
            System.IO.File.Copy(staged, publication);
            using (var handle = System.IO.File.OpenHandle(publication, FileMode.Open, FileAccess.ReadWrite))
                RandomAccess.FlushToDisk(handle);
            System.IO.File.Move(publication, target, overwrite: true);
            FlushDirectory(folder);
            foreach (var old in PageFiles(folder).Where(file => PageNumber(file) == PageNumber(target) && file != target))
                System.IO.File.Delete(old);
            FlushDirectory(folder);
            System.IO.File.Delete(journal);
            FlushDirectory(folder);
            System.IO.File.Delete(staged);
        }
        finally
        {
            System.IO.File.Delete(publication);
        }
    }

    void FlushAncestors(string folder)
    {
        for (string? directory = folder; directory is not null; directory = Path.GetDirectoryName(directory))
            FlushDirectory(directory);
    }

    /// <summary>A new job ID.</summary>
    public static string NewId() => Guid.CreateVersion7().ToString("N");

    public static bool IsValidId(string? jobId) => jobId is not null && IdPattern().IsMatch(jobId);

    // The ID becomes a path, so only IDs of the form kenny creates are accepted.
    internal string PathOf(string jobId)
    {
        if (!IsValidId(jobId))
            throw new ArgumentException("Not a job ID.", nameof(jobId));
        return Path.Combine(Root, jobId);
    }

    static IEnumerable<string> PageFiles(string folder) =>
        Directory.EnumerateFiles(folder, "page-*").Where(f => PageNumber(f) > 0);

    static int PageNumber(string file)
    {
        var match = PageName().Match(Path.GetFileName(file));
        return match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
    }

    static string Extension(string? contentType) => contentType switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "application/pdf" => ".pdf",
        _ => ".bin",
    };

    static void CreatePrivate(string folder)
    {
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(folder);
        else
            Directory.CreateDirectory(folder, Private);
    }

    [GeneratedRegex(@"^[0-9a-f]{32}\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^(enhanced/page-\d{3,}\.jpg|pages\.json|document\.pdf|original\.pdf|import-original\.bin|import-source\.sha256|ocr-mistral-state\.txt|ai-(reply|tags-reply)\.json|review\.json|ocr-(tesseract|mistral|embedded)(-pages\.json|\.txt))\z")]
    private static partial Regex FileName();

    [GeneratedRegex(@"^page-(\d{3,})\.(jpg|png|pdf|bin)\z")]
    private static partial Regex PageName();

    [GeneratedRegex(@"^\.tmp-[0-9a-f]{32}\z")]
    private static partial Regex TemporaryName();
}
