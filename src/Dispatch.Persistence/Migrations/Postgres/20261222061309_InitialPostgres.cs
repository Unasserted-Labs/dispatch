using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Dispatch.Persistence.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class InitialPostgres : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Accounts",
                columns: table => new
                {
                    MailboxId = table.Column<string>(type: "text", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Accounts", x => x.MailboxId);
                });

            migrationBuilder.CreateTable(
                name: "Activity",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    At = table.Column<long>(type: "bigint", nullable: false),
                    Actor = table.Column<string>(type: "text", nullable: false),
                    Action = table.Column<string>(type: "text", nullable: false),
                    Detail = table.Column<string>(type: "text", nullable: false),
                    Thread = table.Column<string>(type: "text", nullable: true),
                    Task = table.Column<string>(type: "text", nullable: true),
                    MailboxId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Activity", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Activity_Accounts_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Accounts",
                        principalColumn: "MailboxId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Blocked",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Email = table.Column<string>(type: "text", nullable: false),
                    MailboxId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Blocked", x => x.Sequence);
                    table.ForeignKey(
                        name: "FK_Blocked_Accounts_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Accounts",
                        principalColumn: "MailboxId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Contacts",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Email = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Tags = table.Column<string>(type: "text", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: false),
                    MailboxId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contacts", x => x.Sequence);
                    table.ForeignKey(
                        name: "FK_Contacts_Accounts_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Accounts",
                        principalColumn: "MailboxId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Grants",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Id = table.Column<string>(type: "text", nullable: true),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Hash = table.Column<string>(type: "text", nullable: false),
                    Scopes = table.Column<string>(type: "text", nullable: false),
                    Live = table.Column<bool>(type: "boolean", nullable: false),
                    Revoked = table.Column<bool>(type: "boolean", nullable: false),
                    MailboxId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Grants", x => x.Sequence);
                    table.ForeignKey(
                        name: "FK_Grants_Accounts_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Accounts",
                        principalColumn: "MailboxId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Jobs",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Id = table.Column<string>(type: "text", nullable: true),
                    Thread = table.Column<string>(type: "text", nullable: false),
                    Origin = table.Column<string>(type: "text", nullable: false),
                    Requester = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Instruction = table.Column<string>(type: "text", nullable: false),
                    Due = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Result = table.Column<string>(type: "text", nullable: false),
                    CanSend = table.Column<bool>(type: "boolean", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    Anchor = table.Column<string>(type: "text", nullable: false),
                    Mode = table.Column<bool>(type: "boolean", nullable: false),
                    EventKey = table.Column<string>(type: "text", nullable: true),
                    Draft = table.Column<string>(type: "text", nullable: true),
                    MailboxId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Jobs", x => x.Sequence);
                    table.ForeignKey(
                        name: "FK_Jobs_Accounts_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Accounts",
                        principalColumn: "MailboxId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Messages",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Id = table.Column<string>(type: "text", nullable: true),
                    Thread = table.Column<string>(type: "text", nullable: false),
                    External = table.Column<string>(type: "text", nullable: false),
                    Mid = table.Column<string>(type: "text", nullable: true),
                    Native = table.Column<string>(type: "text", nullable: true),
                    Sender = table.Column<string>(type: "text", nullable: false),
                    Recipient = table.Column<string>(type: "text", nullable: false),
                    Subject = table.Column<string>(type: "text", nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    At = table.Column<long>(type: "bigint", nullable: false),
                    Direction = table.Column<string>(type: "text", nullable: false),
                    Safe = table.Column<bool>(type: "boolean", nullable: false),
                    State = table.Column<string>(type: "text", nullable: false),
                    Reference = table.Column<string>(type: "text", nullable: true),
                    Imported = table.Column<long>(type: "bigint", nullable: false),
                    Author = table.Column<string>(type: "text", nullable: false),
                    Parent = table.Column<string>(type: "text", nullable: true),
                    MailboxId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Messages", x => x.Sequence);
                    table.ForeignKey(
                        name: "FK_Messages_Accounts_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Accounts",
                        principalColumn: "MailboxId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Settings",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Key = table.Column<string>(type: "text", nullable: false),
                    Value = table.Column<string>(type: "text", nullable: false),
                    MailboxId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Settings", x => x.Sequence);
                    table.ForeignKey(
                        name: "FK_Settings_Accounts_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Accounts",
                        principalColumn: "MailboxId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Usage",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    At = table.Column<long>(type: "bigint", nullable: false),
                    MailboxId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Usage", x => x.Sequence);
                    table.ForeignKey(
                        name: "FK_Usage_Accounts_MailboxId",
                        column: x => x.MailboxId,
                        principalTable: "Accounts",
                        principalColumn: "MailboxId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Activity_MailboxId",
                table: "Activity",
                column: "MailboxId");

            migrationBuilder.CreateIndex(
                name: "IX_Blocked_MailboxId_Email",
                table: "Blocked",
                columns: new[] { "MailboxId", "Email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Contacts_MailboxId_Email",
                table: "Contacts",
                columns: new[] { "MailboxId", "Email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Grants_MailboxId_Hash",
                table: "Grants",
                columns: new[] { "MailboxId", "Hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Grants_MailboxId_Id",
                table: "Grants",
                columns: new[] { "MailboxId", "Id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_MailboxId_EventKey",
                table: "Jobs",
                columns: new[] { "MailboxId", "EventKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_MailboxId_Id",
                table: "Jobs",
                columns: new[] { "MailboxId", "Id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_MailboxId_Status_Due",
                table: "Jobs",
                columns: new[] { "MailboxId", "Status", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_MailboxId_Thread_Status",
                table: "Jobs",
                columns: new[] { "MailboxId", "Thread", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_MailboxId_External",
                table: "Messages",
                columns: new[] { "MailboxId", "External" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Messages_MailboxId_Id",
                table: "Messages",
                columns: new[] { "MailboxId", "Id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Messages_MailboxId_Mid",
                table: "Messages",
                columns: new[] { "MailboxId", "Mid" });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_MailboxId_Thread_At_Sequence",
                table: "Messages",
                columns: new[] { "MailboxId", "Thread", "At", "Sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_Settings_MailboxId_Key",
                table: "Settings",
                columns: new[] { "MailboxId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Usage_MailboxId",
                table: "Usage",
                column: "MailboxId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Activity");

            migrationBuilder.DropTable(
                name: "Blocked");

            migrationBuilder.DropTable(
                name: "Contacts");

            migrationBuilder.DropTable(
                name: "Grants");

            migrationBuilder.DropTable(
                name: "Jobs");

            migrationBuilder.DropTable(
                name: "Messages");

            migrationBuilder.DropTable(
                name: "Settings");

            migrationBuilder.DropTable(
                name: "Usage");

            migrationBuilder.DropTable(
                name: "Accounts");
        }
    }
}
