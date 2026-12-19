using System.Text.RegularExpressions;
using Kenny.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Jobs;

/// <summary>
/// The private folder of each job. Folders get mode 700; files are written to a temporary name and renamed,
/// so a crash never leaves a half-written page. The page files are the record of which pages exist.
/// </summary>
public sealed partial class JobFolders(IOptions<KennyOptions> options)
{
    const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public string Root => Path.GetFullPath(options.Value.Jobs.Folder);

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
        await File.WriteAllBytesAsync(temp, data, cancellationToken).ConfigureAwait(false);
        foreach (var old in PageFiles(folder).Where(f => PageNumber(f) == number && f != target))
            File.Delete(old);
        File.Move(temp, target, overwrite: true);
    }

    /// <summary>The page files of a job in page order.</summary>
    public IReadOnlyList<string> Pages(string jobId)
    {
        var folder = PathOf(jobId);
        return Directory.Exists(folder) ? PageFiles(folder).OrderBy(PageNumber).ToList() : [];
    }

    /// <summary>The file of page <paramref name="number"/>, or null.</summary>
    public string? Page(string jobId, int number) => Pages(jobId).FirstOrDefault(f => PageNumber(f) == number);

    public void Delete(string jobId)
    {
        var folder = PathOf(jobId);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    /// <summary>Removes leftovers of writes that a crash interrupted.</summary>
    public void RemoveTemporaryFiles(string jobId)
    {
        var folder = PathOf(jobId);
        if (!Directory.Exists(folder))
            return;
        foreach (var temp in Directory.EnumerateFiles(folder, ".tmp-*"))
            File.Delete(temp);
    }

    /// <summary>A new job ID.</summary>
    public static string NewId() => Guid.CreateVersion7().ToString("N");

    public static bool IsValidId(string? jobId) => jobId is not null && IdPattern().IsMatch(jobId);

    // The ID becomes a path, so only IDs of the form kenny creates are accepted.
    string PathOf(string jobId)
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

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^page-(\d{3,})\.(jpg|png|pdf|bin)$")]
    private static partial Regex PageName();
}
