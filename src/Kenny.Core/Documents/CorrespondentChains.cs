using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Documents;

/// <summary>Resolves merged correspondents to the active identity they ended up in, following chains of merges.</summary>
internal sealed class CorrespondentChains
{
    readonly Dictionary<int, int> _parents;

    CorrespondentChains(Dictionary<int, int> parents) => _parents = parents;

    public static async Task<CorrespondentChains> LoadAsync(KennyDb db, CancellationToken cancellationToken) =>
        new(await db.Set<Correspondent>().AsNoTracking().Where(c => c.MergedIntoId != null)
            .Select(c => new { c.Id, Parent = c.MergedIntoId!.Value })
            .ToDictionaryAsync(c => c.Id, c => c.Parent, cancellationToken).ConfigureAwait(false));

    public int Active(int id)
    {
        // The hop limit keeps a corrupt cycle from looping forever.
        for (var hops = 0; hops <= _parents.Count && _parents.TryGetValue(id, out var parent); hops++)
            id = parent;
        return id;
    }

    public static async Task<int?> ActiveAsync(KennyDb db, int id, CancellationToken cancellationToken)
    {
        if (!await db.Set<Correspondent>().AsNoTracking().AnyAsync(c => c.Id == id, cancellationToken).ConfigureAwait(false))
            return null;
        return (await LoadAsync(db, cancellationToken).ConfigureAwait(false)).Active(id);
    }
}
