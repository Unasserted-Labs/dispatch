using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dispatch.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CreatorRoutes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Contacts_WorkspaceId_Email",
                table: "Contacts");

            migrationBuilder.CreateTable(
                name: "ContactRoutes",
                columns: table => new
                {
                    RowId = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContactId = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    Destination = table.Column<string>(type: "TEXT", nullable: false),
                    Source = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactRoutes", x => x.RowId);
                    table.UniqueConstraint("AK_ContactRoutes_WorkspaceId_Id", x => new { x.WorkspaceId, x.Id });
                    table.ForeignKey(
                        name: "FK_ContactRoutes_Contacts_WorkspaceId_ContactId",
                        columns: x => new { x.WorkspaceId, x.ContactId },
                        principalTable: "Contacts",
                        principalColumns: new[] { "WorkspaceId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ContactRoutes_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_WorkspaceId_Email",
                table: "Contacts",
                columns: new[] { "WorkspaceId", "Email" },
                unique: true,
                filter: "Email <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_ContactRoutes_WorkspaceId_ContactId_Kind_Destination",
                table: "ContactRoutes",
                columns: new[] { "WorkspaceId", "ContactId", "Kind", "Destination" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContactRoutes_WorkspaceId_RowId",
                table: "ContactRoutes",
                columns: new[] { "WorkspaceId", "RowId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContactRoutes");

            migrationBuilder.DropIndex(
                name: "IX_Contacts_WorkspaceId_Email",
                table: "Contacts");

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_WorkspaceId_Email",
                table: "Contacts",
                columns: new[] { "WorkspaceId", "Email" },
                unique: true);
        }
    }
}
