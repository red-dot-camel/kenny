using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;

#nullable disable
#pragma warning disable CA1861 // EF-generated migration operations use inline property arrays.

namespace Kenny.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCorrespondentConsolidation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_correspondents_name",
                table: "correspondents");

            migrationBuilder.AddColumn<int>(
                name: "merged_into_id",
                table: "correspondents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "normalized_name",
                table: "correspondents",
                type: "character varying(4096)",
                maxLength: 4096,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "revision",
                table: "correspondents",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                UPDATE correspondents
                SET normalized_name = replace(
                    lower(regexp_replace(name, '[^[:alnum:]]', '', 'g')),
                    'ß', 'ss');
                ALTER TABLE correspondents ALTER COLUMN normalized_name DROP DEFAULT;
                """);

            migrationBuilder.CreateTable(
                name: "correspondent_aliases",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    correspondent_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    created = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    consolidation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    search = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: false, computedColumnSql: "kenny_search_vector(name)", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correspondent_aliases", x => x.id);
                    table.ForeignKey(
                        name: "fk_correspondent_aliases_correspondents_correspondent_id",
                        column: x => x.correspondent_id,
                        principalTable: "correspondents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "correspondent_consolidations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    canonical_id = table.Column<int>(type: "integer", nullable: false),
                    canonical_name_before = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    canonical_normalized_name_before = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    canonical_name_after = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    canonical_revision_after = table.Column<int>(type: "integer", nullable: false),
                    created_by_id = table.Column<int>(type: "integer", nullable: false),
                    created = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    undone = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    undone_by_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correspondent_consolidations", x => x.id);
                    table.ForeignKey(
                        name: "fk_correspondent_consolidations_accounts_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_correspondent_consolidations_accounts_undone_by_id",
                        column: x => x.undone_by_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_correspondent_consolidations_correspondents_canonical_id",
                        column: x => x.canonical_id,
                        principalTable: "correspondents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "correspondent_match_exclusions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    left_correspondent_id = table.Column<int>(type: "integer", nullable: false),
                    right_correspondent_id = table.Column<int>(type: "integer", nullable: false),
                    created = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correspondent_match_exclusions", x => x.id);
                    table.CheckConstraint("ck_correspondent_match_exclusions_pair", "left_correspondent_id > 0 AND right_correspondent_id > 0 AND left_correspondent_id < right_correspondent_id");
                    table.ForeignKey(
                        name: "fk_correspondent_match_exclusions_correspondents_left_correspo",
                        column: x => x.left_correspondent_id,
                        principalTable: "correspondents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_correspondent_match_exclusions_correspondents_right_corresp",
                        column: x => x.right_correspondent_id,
                        principalTable: "correspondents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "correspondent_pending_matches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    correspondent_id = table.Column<int>(type: "integer", nullable: false),
                    input_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    candidate_ids = table.Column<int[]>(type: "integer[]", nullable: false),
                    source = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_item_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    state = table.Column<string>(type: "text", nullable: false),
                    created = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    resolved = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correspondent_pending_matches", x => x.id);
                    table.ForeignKey(
                        name: "fk_correspondent_pending_matches_correspondents_correspondent_",
                        column: x => x.correspondent_id,
                        principalTable: "correspondents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "correspondent_consolidation_documents",
                columns: table => new
                {
                    consolidation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    correspondent_id_before = table.Column<int>(type: "integer", nullable: false),
                    revision_after = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correspondent_consolidation_documents", x => new { x.consolidation_id, x.document_id });
                    table.ForeignKey(
                        name: "fk_correspondent_consolidation_documents_correspondent_consoli",
                        column: x => x.consolidation_id,
                        principalTable: "correspondent_consolidations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_correspondent_consolidation_documents_correspondents_corres",
                        column: x => x.correspondent_id_before,
                        principalTable: "correspondents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "correspondent_consolidation_members",
                columns: table => new
                {
                    consolidation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    correspondent_id = table.Column<int>(type: "integer", nullable: false),
                    name_before = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    normalized_name_before = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    revision_before = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correspondent_consolidation_members", x => new { x.consolidation_id, x.correspondent_id });
                    table.ForeignKey(
                        name: "fk_correspondent_consolidation_members_correspondent_consolida",
                        column: x => x.consolidation_id,
                        principalTable: "correspondent_consolidations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_correspondent_consolidation_members_correspondents_correspo",
                        column: x => x.correspondent_id,
                        principalTable: "correspondents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_correspondents_merged_into_id",
                table: "correspondents",
                column: "merged_into_id");

            migrationBuilder.CreateIndex(
                name: "ix_correspondents_name",
                table: "correspondents",
                column: "name",
                unique: true,
                filter: "merged_into_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_correspondents_normalized_name_trgm",
                table: "correspondents",
                column: "normalized_name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_aliases_consolidation_id",
                table: "correspondent_aliases",
                column: "consolidation_id");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_aliases_correspondent_id_name",
                table: "correspondent_aliases",
                columns: new[] { "correspondent_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_aliases_normalized_name_trgm",
                table: "correspondent_aliases",
                column: "normalized_name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_consolidation_documents_correspondent_id_befo",
                table: "correspondent_consolidation_documents",
                column: "correspondent_id_before");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_consolidation_members_correspondent_id",
                table: "correspondent_consolidation_members",
                column: "correspondent_id");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_consolidations_canonical_id",
                table: "correspondent_consolidations",
                column: "canonical_id");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_consolidations_created",
                table: "correspondent_consolidations",
                column: "created");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_consolidations_created_by_id",
                table: "correspondent_consolidations",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_consolidations_undone_by_id",
                table: "correspondent_consolidations",
                column: "undone_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_match_exclusions_left_correspondent_id_right_",
                table: "correspondent_match_exclusions",
                columns: new[] { "left_correspondent_id", "right_correspondent_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_match_exclusions_right_correspondent_id",
                table: "correspondent_match_exclusions",
                column: "right_correspondent_id");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_pending_matches_correspondent_id",
                table: "correspondent_pending_matches",
                column: "correspondent_id");

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_pending_matches_correspondent_id_source_sourc",
                table: "correspondent_pending_matches",
                columns: new[] { "correspondent_id", "source", "source_item_id", "input_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_correspondent_pending_matches_state_created",
                table: "correspondent_pending_matches",
                columns: new[] { "state", "created" });

            migrationBuilder.AddForeignKey(
                name: "fk_correspondents_correspondents_merged_into_id",
                table: "correspondents",
                column: "merged_into_id",
                principalTable: "correspondents",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_correspondents_correspondents_merged_into_id",
                table: "correspondents");

            migrationBuilder.DropTable(
                name: "correspondent_aliases");

            migrationBuilder.DropTable(
                name: "correspondent_consolidation_documents");

            migrationBuilder.DropTable(
                name: "correspondent_consolidation_members");

            migrationBuilder.DropTable(
                name: "correspondent_match_exclusions");

            migrationBuilder.DropTable(
                name: "correspondent_pending_matches");

            migrationBuilder.DropTable(
                name: "correspondent_consolidations");

            migrationBuilder.DropIndex(
                name: "ix_correspondents_merged_into_id",
                table: "correspondents");

            migrationBuilder.DropIndex(
                name: "ix_correspondents_name",
                table: "correspondents");

            migrationBuilder.DropIndex(
                name: "ix_correspondents_normalized_name_trgm",
                table: "correspondents");

            migrationBuilder.DropColumn(
                name: "merged_into_id",
                table: "correspondents");

            migrationBuilder.DropColumn(
                name: "normalized_name",
                table: "correspondents");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "correspondents");

            migrationBuilder.CreateIndex(
                name: "ix_correspondents_name",
                table: "correspondents",
                column: "name",
                unique: true);
        }
    }
}
