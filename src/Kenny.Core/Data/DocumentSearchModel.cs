using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace Kenny.Core.Data;

/// <summary>
/// The derived search data: PostgreSQL computes every vector from its own row, and triggers of the migration collect
/// the words in <see cref="SearchWord"/>. None of it is authoritative; docs/design.md, "Classic archive search".
/// </summary>
internal static class DocumentSearchModel
{
    /// <summary>The words of the row itself, folded and split by <c>kenny_search_vector</c>.</summary>
    public const string Vector = "search";

    public static void Configure(ModelBuilder model)
    {
        model.HasPostgresExtension("pg_trgm");
        model.HasPostgresExtension("vector");
        // Weights keep a phrase inside the title or the summary and tell the two apart when ranking.
        ConfigureVector(model.Entity<Document>(), Vector,
            "setweight(kenny_search_vector(title), 'A') || setweight(kenny_search_vector(summary), 'B')", indexed: true);
        ConfigureVector(model.Entity<Document>(), "search_source", "kenny_search_vector(source_metadata_json ->> 'Content')", indexed: true);
        ConfigureVector(model.Entity<DocumentPageText>(), Vector, "kenny_search_vector(text)", indexed: true);
        ConfigureVector(model.Entity<DocumentFieldValue>(), Vector, "kenny_search_vector(text)", indexed: true);
        // A household has few names, so these are matched when searching and a rename needs no reindexing.
        ConfigureVector(model.Entity<Correspondent>(), Vector, "kenny_search_vector(name)", indexed: false);
        ConfigureVector(model.Entity<CorrespondentAlias>(), Vector, "kenny_search_vector(name)", indexed: false);
        ConfigureVector(model.Entity<DocumentType>(), Vector, "kenny_search_vector(name)", indexed: false);
        ConfigureVector(model.Entity<DocumentTag>(), Vector, "kenny_search_vector(name)", indexed: false);
        ConfigureVector(model.Entity<Job>(), Vector, "kenny_search_vector(original_file_name)", indexed: false);

        model.Entity<SearchWord>(word =>
        {
            word.ToTable("search_words");
            word.HasIndex(w => w.Word);
            word.HasIndex(w => w.German);
            word.HasIndex(w => w.English);
            word.HasIndex(w => w.Word, "word_trgm").HasDatabaseName("ix_search_words_word_trgm").HasMethod("gin").HasOperators("gin_trgm_ops");
            word.HasIndex(w => w.German, "german_trgm").HasDatabaseName("ix_search_words_german_trgm").HasMethod("gin").HasOperators("gin_trgm_ops");
        });

        model.Entity<Document>().HasIndex(d => new { d.DocumentDate, d.Id });
        model.Entity<DocumentFieldValue>().HasIndex(f => new { f.FieldId, f.WholeNumber })
            .HasFilter("whole_number IS NOT NULL");
        model.Entity<DocumentFieldValue>().HasIndex(f => new { f.FieldId, f.Currency, f.Number })
            .HasFilter("number IS NOT NULL");
    }

    static void ConfigureVector<T>(EntityTypeBuilder<T> entity, string column, string source, bool indexed) where T : class
    {
        entity.Property<NpgsqlTsVector>(column).HasComputedColumnSql(source, stored: true).IsRequired();
        if (indexed)
            entity.HasIndex(column).HasMethod("gin");
    }
}
