using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dispatch.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkspaceSuggestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SuggestedBy",
                table: "Workspaces",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SuggestedInstructions",
                table: "Workspaces",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SuggestedName",
                table: "Workspaces",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SuggestedBy",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "SuggestedInstructions",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "SuggestedName",
                table: "Workspaces");
        }
    }
}
