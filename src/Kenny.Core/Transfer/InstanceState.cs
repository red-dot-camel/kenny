using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Maintenance;
using Kenny.Core.Tags;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Transfer;

/// <summary>
/// Decides whether this Kenny is still fresh. Accounts, settings, the archive context with its fields and document
/// types, untouched default tags and what merely opening the pages stores do not count: a new installation has them.
/// </summary>
internal static class InstanceState
{
    public static async Task<List<RestoreBlocker>> FindContentAsync(KennyDb db, CancellationToken cancellationToken)
    {
        var found = new List<RestoreBlocker>();
        async Task CountAsync<T>(RestoreBlockerKind kind, IQueryable<T> rows)
        {
            if (await rows.LongCountAsync(cancellationToken).ConfigureAwait(false) is > 0 and var count)
                found.Add(new(kind, count));
        }

        await CountAsync(RestoreBlockerKind.Documents, db.Documents).ConfigureAwait(false);
        await CountAsync(RestoreBlockerKind.Jobs, db.Jobs).ConfigureAwait(false);
        await CountAsync(RestoreBlockerKind.Correspondents, db.Set<Correspondent>()).ConfigureAwait(false);
        var tags = await db.Set<DocumentTag>().AsNoTracking().Include(t => t.Subjects).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (tags.Count(tag => !IsDefault(tag)) is > 0 and var changed)
            found.Add(new(RestoreBlockerKind.Tags, changed));
        await CountAsync(RestoreBlockerKind.CorrectionRules, db.CorrectionRules).ConfigureAwait(false);
        await CountAsync(RestoreBlockerKind.DeletedDocuments, db.DeletedDocumentSources).ConfigureAwait(false);
        await CountAsync(RestoreBlockerKind.PaperlessImports, db.PaperlessImportJobs).ConfigureAwait(false);
        await CountAsync(RestoreBlockerKind.MaintenanceReviews, db.Set<MaintenanceSessionItem>()).ConfigureAwait(false);
        await CountAsync(RestoreBlockerKind.AiHistory, db.AiTaskRuns.Select(r => r.Id).Concat(db.Costs.Select(c => c.Id))).ConfigureAwait(false);
        return found;
    }

    static bool IsDefault(DocumentTag tag) => tag.Subjects.Count == 0 && tag.Reach == TagReach.Direct
        && DefaultTags.For(UiLanguage.English).Concat(DefaultTags.For(UiLanguage.German)).Any(d =>
            d.Name == tag.Name && d.Rule == tag.Rule && d.Exclusion == tag.Exclusion && d.Mode == tag.Mode);
}
