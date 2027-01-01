using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kenny.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class PreserveDeletedJobLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "has_deleted_document",
                table: "jobs",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "has_deleted_document",
                table: "jobs");
        }
    }
}
