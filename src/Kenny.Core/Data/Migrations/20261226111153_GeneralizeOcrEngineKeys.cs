using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kenny.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class GeneralizeOcrEngineKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_document_page_texts_engine",
                table: "document_page_texts");

            migrationBuilder.RenameColumn(
                name: "mistral_problem",
                table: "jobs",
                newName: "ocr_problem");

            migrationBuilder.RenameColumn(
                name: "mistral_pages",
                table: "jobs",
                newName: "ocr_pages");

            migrationBuilder.RenameColumn(
                name: "mistral_ms",
                table: "jobs",
                newName: "ocr_ms");

            migrationBuilder.RenameColumn(
                name: "mistral_characters",
                table: "jobs",
                newName: "ocr_characters");

            migrationBuilder.AlterColumn<string>(
                name: "text_source",
                table: "jobs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "engine",
                table: "document_page_texts",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AlterColumn<string>(
                name: "engine",
                table: "document_embeddings",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_page_texts_engine",
                table: "document_page_texts",
                sql: "btrim(engine) <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_document_page_texts_engine",
                table: "document_page_texts");

            migrationBuilder.RenameColumn(
                name: "ocr_problem",
                table: "jobs",
                newName: "mistral_problem");

            migrationBuilder.RenameColumn(
                name: "ocr_pages",
                table: "jobs",
                newName: "mistral_pages");

            migrationBuilder.RenameColumn(
                name: "ocr_ms",
                table: "jobs",
                newName: "mistral_ms");

            migrationBuilder.RenameColumn(
                name: "ocr_characters",
                table: "jobs",
                newName: "mistral_characters");

            migrationBuilder.AlterColumn<string>(
                name: "text_source",
                table: "jobs",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "engine",
                table: "document_page_texts",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64);

            migrationBuilder.AlterColumn<string>(
                name: "engine",
                table: "document_embeddings",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_document_page_texts_engine",
                table: "document_page_texts",
                sql: "engine IN ('Tesseract', 'Mistral', 'Embedded')");
        }
    }
}
