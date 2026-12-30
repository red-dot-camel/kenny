using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Tests.Data;

internal sealed class GatedDatabaseFactory(IDbContextFactory<KennyDb> inner, Task ready) : IDbContextFactory<KennyDb>
{
    public KennyDb CreateDbContext() => inner.CreateDbContext();

    public async Task<KennyDb> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        await ready.WaitAsync(cancellationToken);
        return await inner.CreateDbContextAsync(cancellationToken);
    }
}
