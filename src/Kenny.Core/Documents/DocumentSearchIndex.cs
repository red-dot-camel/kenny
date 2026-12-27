using Kenny.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Documents;

/// <summary>
/// Restores the derived search data from the documents. PostgreSQL keeps it current by itself; this repairs a damaged or
/// missing index and never changes a document (docs/deployment.md, "Search data").
/// </summary>
public static class DocumentSearchIndex
{
    static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(30);

    // As created by the migrations. A missing index is created again; the others are rebuilt.
    static readonly (string Name, string Definition)[] s_indexes =
    [
        ("ix_documents_search", "documents USING gin (search)"),
        ("ix_documents_search_source", "documents USING gin (search_source)"),
        ("ix_document_page_texts_search", "document_page_texts USING gin (search)"),
        ("ix_document_field_values_search", "document_field_values USING gin (search)"),
        ("ix_search_words_word", "search_words (word)"),
        ("ix_search_words_german", "search_words (german)"),
        ("ix_search_words_english", "search_words (english)"),
        ("ix_search_words_word_trgm", "search_words USING gin (word gin_trgm_ops)"),
        ("ix_search_words_german_trgm", "search_words USING gin (german gin_trgm_ops)"),
    ];

    /// <summary>
    /// Collects the words again and rebuilds every search index in one transaction, so an interruption leaves the
    /// previous state. Returns the number of documents and of distinct words.
    /// </summary>
    public static async Task<(int Documents, long Words)> RebuildAsync(KennyDb db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        db.Database.SetCommandTimeout(s_timeout);
        long words;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            words = await CollectWordsAsync(db, cancellationToken).ConfigureAwait(false);
            foreach (var (name, definition) in s_indexes)
            {
                // Constant names and definitions, no input.
#pragma warning disable EF1002
                await db.Database.ExecuteSqlRawAsync($"DROP INDEX IF EXISTS {name}; CREATE INDEX {name} ON {definition};", cancellationToken).ConfigureAwait(false);
#pragma warning restore EF1002
            }
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        await db.Database.ExecuteSqlRawAsync("ANALYZE documents, document_page_texts, document_field_values, search_words", cancellationToken).ConfigureAwait(false);
        return (await db.Documents.CountAsync(cancellationToken).ConfigureAwait(false), words);
    }

    /// <summary>Lists exactly the words that the archive now contains. Writers wait until the transaction ends.</summary>
    internal static async Task<long> CollectWordsAsync(KennyDb db, CancellationToken cancellationToken)
    {
        db.Database.SetCommandTimeout(s_timeout);
        return await db.Database.SqlQuery<long>($"""SELECT kenny_search_rebuild() AS "Value" """).SingleAsync(cancellationToken).ConfigureAwait(false);
    }
}
