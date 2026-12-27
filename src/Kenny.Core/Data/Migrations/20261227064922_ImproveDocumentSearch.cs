using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;

#nullable disable

namespace Kenny.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ImproveDocumentSearch : Migration
    {
        private static readonly string[] TrigramOperators = ["gin_trgm_ops"];

        // The columns that a row's own words come from; a changed word reaches search_words in the same transaction.
        private static readonly (string Table, string Columns)[] Sources =
        [
            ("documents", "title, summary, source_metadata_json"), ("document_page_texts", "text"), ("document_field_values", "text"),
            ("correspondents", "name"), ("document_types", "name"), ("document_tags", "name"), ("jobs", "original_file_name"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_documents_search_english",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_documents_search_german",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_documents_search_trgm",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_document_page_texts_search_english",
                table: "document_page_texts");

            migrationBuilder.DropIndex(
                name: "ix_document_page_texts_search_german",
                table: "document_page_texts");

            migrationBuilder.DropIndex(
                name: "ix_document_page_texts_search_trgm",
                table: "document_page_texts");

            migrationBuilder.Sql("DROP FUNCTION kenny_search_passage(text, text, text);");

            migrationBuilder.DropColumn(
                name: "search_english",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "search_german",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "search_text",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "search_english",
                table: "document_page_texts");

            migrationBuilder.DropColumn(
                name: "search_german",
                table: "document_page_texts");

            // The same folding as Kenny.Core.Documents.SearchText. NFKC resolves ligatures and full-width forms; a word that a
            // line break divided is joined again, but not "Haus- und Garten" or a name such as "Müller-Lüdenscheid".
            migrationBuilder.Sql("""
                CREATE FUNCTION kenny_search_fold(value text) RETURNS text
                LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
                    SELECT regexp_replace(normalize(
                        replace(replace(replace(replace(replace(replace(replace(replace(
                            lower(regexp_replace(
                                regexp_replace(normalize(value, NFKC), '[\u00AD\u200B-\u200D\u2060\uFEFF]', '', 'g') COLLATE pg_catalog.pg_c_utf8,
                                '([[:alpha:]])[-\u2010\u2011\u00AC][ \t]*\r?\n[ \t]*(?!(?:und|oder|bzw|and|or)\M)([[:lower:]])', '\1\2', 'g')),
                            'ä', 'ae'), 'ö', 'oe'), 'ü', 'ue'), 'ß', 'ss'), 'æ', 'ae'), 'œ', 'oe'), 'ø', 'o'), 'ł', 'l'),
                        NFKD), '[\u0300-\u036F]', '', 'g')
                $$;
                """);

            // Words and numbers with their positions, divided where letters meet digits, so that a phrase finds an identifier
            // with any punctuation. "=re2025004231" is the same identifier, IBAN or hyphenated word written without any.
            // A tsvector holds at most 1 MB. Above 250 kB of text, words lose their positions instead of failing the document.
            migrationBuilder.Sql("""
                CREATE FUNCTION kenny_search_vector(value text) RETURNS tsvector
                LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
                    WITH folded AS MATERIALIZED (
                        SELECT public.kenny_search_fold(coalesce(value, '')) COLLATE pg_catalog.pg_c_utf8 AS body
                    ), words AS MATERIALIZED (
                        SELECT regexp_replace(regexp_replace(regexp_replace(body, '[^[:alnum:]]+', ' ', 'g'),
                            '([[:alpha:]])([[:digit:]])', '\1 \2', 'g'), '([[:digit:]])([[:alpha:]])', '\1 \2', 'g') AS body
                        FROM folded
                    ), runs AS (
                        SELECT regexp_replace(run[1], '[^[:alnum:]]+', '', 'g') AS joined
                        FROM folded, regexp_matches(body, '([[:alnum:]]+(?:[-\u2010\u2011\u2013/._][[:alnum:]]+)+'
                            '|[[:alpha:]]+[[:digit:]][[:alnum:]]*|[[:digit:]]+[[:alpha:]][[:alnum:]]*)', 'g') AS run
                        UNION
                        SELECT replace(run[1], ' ', '')
                        FROM folded, regexp_matches(body, '\m([a-z]{2}[0-9]{2}(?: [0-9a-z]{4}){3,7}(?: [0-9a-z]{1,3})?)\M', 'g') AS run
                    ), joined AS (
                        SELECT coalesce(string_agg('''=' || joined || ''':1', ' '), '')::tsvector AS search
                        FROM (
                            SELECT joined, sum(octet_length(joined) + 8) OVER (ORDER BY joined) AS total
                            FROM runs WHERE char_length(joined) BETWEEN 4 AND 64
                        ) AS bounded
                        WHERE total <= 200000
                    )
                    SELECT CASE WHEN octet_length(words.body) <= 250000 THEN to_tsvector('pg_catalog.simple', words.body)
                        ELSE (
                            SELECT array_to_tsvector(array_agg(word)) FROM (
                                SELECT word, sum(octet_length(word) + 1) OVER (ORDER BY word) AS total
                                FROM (SELECT DISTINCT word FROM regexp_split_to_table(words.body, ' ') AS word) AS single
                                WHERE char_length(word) BETWEEN 1 AND 64
                            ) AS bounded
                            WHERE total <= 800000
                        ) END || joined.search
                    FROM words, joined
                $$;
                """);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search",
                table: "jobs",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "kenny_search_vector(original_file_name)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search",
                table: "documents",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "setweight(kenny_search_vector(title), 'A') || setweight(kenny_search_vector(summary), 'B')",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search_source",
                table: "documents",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "kenny_search_vector(source_metadata_json ->> 'Content')",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search",
                table: "document_types",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "kenny_search_vector(name)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search",
                table: "document_tags",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "kenny_search_vector(name)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search",
                table: "document_page_texts",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "kenny_search_vector(text)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search",
                table: "document_field_values",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "kenny_search_vector(text)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search",
                table: "correspondents",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "kenny_search_vector(name)",
                stored: true);

            migrationBuilder.CreateTable(
                name: "search_words",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    word = table.Column<string>(type: "text", nullable: false),
                    german = table.Column<string>(type: "text", nullable: false),
                    english = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_search_words", x => x.id);
                });

            // The word list may name a word twice or keep one that is gone, so writers never wait for each other: there is no
            // unique index, and nothing is removed except by a rebuild, which holds off every writer.
            migrationBuilder.Sql("""
                CREATE FUNCTION kenny_search_learn(own tsvector) RETURNS void
                LANGUAGE sql SET search_path FROM CURRENT AS $$
                    INSERT INTO search_words (word, german, english)
                    SELECT lexeme, coalesce((ts_lexize('pg_catalog.german_stem', lexeme))[1], lexeme),
                        coalesce((ts_lexize('pg_catalog.english_stem', lexeme))[1], lexeme)
                    FROM unnest(own) AS o
                    WHERE lexeme ~ '^[^=0-9]{3,40}$' AND NOT EXISTS (SELECT 1 FROM search_words AS known WHERE known.word = o.lexeme)
                $$;

                CREATE FUNCTION kenny_search_collect() RETURNS trigger
                LANGUAGE plpgsql SET search_path FROM CURRENT AS $$
                BEGIN
                    PERFORM kenny_search_learn(NEW.search);
                    IF TG_TABLE_NAME = 'documents' THEN
                        PERFORM kenny_search_learn(NEW.search_source);
                    END IF;
                    RETURN NULL;
                END;
                $$;

                CREATE FUNCTION kenny_search_rebuild() RETURNS bigint
                LANGUAGE plpgsql SET search_path FROM CURRENT AS $$
                DECLARE
                    words bigint;
                BEGIN
                    LOCK TABLE documents, document_page_texts, document_field_values, correspondents, document_types, document_tags, jobs
                        IN SHARE MODE;
                    TRUNCATE search_words RESTART IDENTITY;
                    INSERT INTO search_words (word, german, english)
                    SELECT lexeme, coalesce((ts_lexize('pg_catalog.german_stem', lexeme))[1], lexeme),
                        coalesce((ts_lexize('pg_catalog.english_stem', lexeme))[1], lexeme)
                    FROM (
                        SELECT lexeme FROM documents, unnest(search)
                        UNION SELECT lexeme FROM documents, unnest(search_source)
                        UNION SELECT lexeme FROM document_page_texts, unnest(search)
                        UNION SELECT lexeme FROM document_field_values, unnest(search)
                        UNION SELECT lexeme FROM correspondents, unnest(search)
                        UNION SELECT lexeme FROM document_types, unnest(search)
                        UNION SELECT lexeme FROM document_tags, unnest(search)
                        UNION SELECT lexeme FROM jobs, unnest(search)
                    ) AS every_word
                    WHERE lexeme ~ '^[^=0-9]{3,40}$';
                    GET DIAGNOSTICS words = ROW_COUNT;
                    RETURN words;
                END;
                $$;

                SELECT kenny_search_rebuild();
                """);
            foreach (var (table, columns) in Sources)
                migrationBuilder.Sql($"""
                    CREATE TRIGGER kenny_search_collect AFTER INSERT OR UPDATE OF {columns} ON {table}
                    FOR EACH ROW EXECUTE FUNCTION kenny_search_collect();
                    """);

            migrationBuilder.CreateIndex(
                name: "ix_documents_search",
                table: "documents",
                column: "search")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_documents_search_source",
                table: "documents",
                column: "search_source")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_document_page_texts_search",
                table: "document_page_texts",
                column: "search")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_document_field_values_search",
                table: "document_field_values",
                column: "search")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_search_words_english",
                table: "search_words",
                column: "english");

            migrationBuilder.CreateIndex(
                name: "ix_search_words_german",
                table: "search_words",
                column: "german");

            migrationBuilder.CreateIndex(
                name: "ix_search_words_german_trgm",
                table: "search_words",
                column: "german")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", TrigramOperators);

            migrationBuilder.CreateIndex(
                name: "ix_search_words_word",
                table: "search_words",
                column: "word");

            migrationBuilder.CreateIndex(
                name: "ix_search_words_word_trgm",
                table: "search_words",
                column: "word")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", TrigramOperators);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, _) in Sources)
                migrationBuilder.Sql($"DROP TRIGGER kenny_search_collect ON {table};");
            migrationBuilder.Sql("DROP FUNCTION kenny_search_rebuild(); DROP FUNCTION kenny_search_collect(); DROP FUNCTION kenny_search_learn(tsvector);");
            migrationBuilder.DropTable(
                name: "search_words");

            migrationBuilder.DropIndex(
                name: "ix_documents_search",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_documents_search_source",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "ix_document_page_texts_search",
                table: "document_page_texts");

            migrationBuilder.DropIndex(
                name: "ix_document_field_values_search",
                table: "document_field_values");

            migrationBuilder.DropColumn(
                name: "search",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "search",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "search_source",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "search",
                table: "document_types");

            migrationBuilder.DropColumn(
                name: "search",
                table: "document_tags");

            migrationBuilder.DropColumn(
                name: "search",
                table: "document_page_texts");

            migrationBuilder.DropColumn(
                name: "search",
                table: "document_field_values");

            migrationBuilder.DropColumn(
                name: "search",
                table: "correspondents");

            migrationBuilder.Sql("DROP FUNCTION kenny_search_vector(text); DROP FUNCTION kenny_search_fold(text);");
            migrationBuilder.Sql("""
                CREATE FUNCTION kenny_search_passage(body text, term text, mode text) RETURNS text
                LANGUAGE plpgsql STABLE STRICT PARALLEL SAFE AS $$
                DECLARE
                    clean text := translate(body, chr(1) || chr(2), '  ');
                    start_at integer;
                    match_length integer;
                    context_start integer;
                    context_end integer;
                    config regconfig;
                BEGIN
                    IF mode IN ('german', 'english') THEN
                        config := ('pg_catalog.' || mode)::regconfig;
                        RETURN ts_headline(config, clean, plainto_tsquery(config, term),
                            'MaxFragments=1, MinWords=5, MaxWords=25, StartSel="' || chr(1) ||
                            '", StopSel="' || chr(2) || '"');
                    ELSIF mode = 'partial' THEN
                        start_at := strpos(lower(clean), lower(term));
                        match_length := char_length(term);
                    ELSE
                        SELECT position, char_length(part) INTO start_at, match_length
                        FROM (
                            SELECT parts[1] AS part,
                                1 + coalesce(sum(char_length(parts[1])) OVER (
                                    ORDER BY n ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS position
                            FROM regexp_matches(clean, '[[:alnum:]]+|[^[:alnum:]]+', 'g')
                                WITH ORDINALITY AS tokens(parts, n)
                        ) AS words
                        WHERE part ~ '^[[:alnum:]]'
                        ORDER BY strict_word_similarity(term, part) DESC, position
                        LIMIT 1;
                    END IF;

                    IF start_at IS NULL OR start_at = 0 THEN
                        RETURN left(clean, 100);
                    END IF;
                    context_start := greatest(1, start_at - 50);
                    context_end := start_at + match_length + 50;
                    RETURN CASE WHEN context_start > 1 THEN '...' ELSE '' END ||
                        substr(clean, context_start, start_at - context_start) ||
                        chr(1) || substr(clean, start_at, match_length) || chr(2) ||
                        substr(clean, start_at + match_length, 50) ||
                        CASE WHEN context_end <= char_length(clean) THEN '...' ELSE '' END;
                END;
                $$;
                """);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search_english",
                table: "documents",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "to_tsvector('pg_catalog.english'::regconfig, title || ' ' || summary || ' ' || coalesce(source_metadata_json ->> 'Content', ''))",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search_german",
                table: "documents",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "to_tsvector('pg_catalog.german'::regconfig, title || ' ' || summary || ' ' || coalesce(source_metadata_json ->> 'Content', ''))",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "search_text",
                table: "documents",
                type: "text",
                nullable: false,
                computedColumnSql: "title || ' ' || summary || ' ' || coalesce(source_metadata_json ->> 'Content', '')",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search_english",
                table: "document_page_texts",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "to_tsvector('pg_catalog.english'::regconfig, text)",
                stored: true);

            migrationBuilder.AddColumn<NpgsqlTsVector>(
                name: "search_german",
                table: "document_page_texts",
                type: "tsvector",
                nullable: false,
                computedColumnSql: "to_tsvector('pg_catalog.german'::regconfig, text)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ix_documents_search_english",
                table: "documents",
                column: "search_english")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_documents_search_german",
                table: "documents",
                column: "search_german")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_documents_search_trgm",
                table: "documents",
                column: "search_text")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", TrigramOperators);

            migrationBuilder.CreateIndex(
                name: "ix_document_page_texts_search_english",
                table: "document_page_texts",
                column: "search_english")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_document_page_texts_search_german",
                table: "document_page_texts",
                column: "search_german")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_document_page_texts_search_trgm",
                table: "document_page_texts",
                column: "text")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", TrigramOperators);
        }
    }
}
