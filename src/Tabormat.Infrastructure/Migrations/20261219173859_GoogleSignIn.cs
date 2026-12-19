using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GoogleSignIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HasPassword",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "ExternalLogins",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalLogins", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExternalLogins_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExternalSignInRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StateHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    BindingHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CodeVerifier = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Nonce = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ReturnUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    LinkUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CallbackAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ResultUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResultSubject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    UserSecurityStamp = table.Column<Guid>(type: "uuid", nullable: true),
                    ResultError = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    TicketHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    TicketExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConsumedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalSignInRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExternalSignInRequests_Users_LinkUserId",
                        column: x => x.LinkUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ExternalSignInRequests_Users_ResultUserId",
                        column: x => x.ResultUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "InstanceSignInSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    GoogleClientId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    GoogleClientSecretCipher = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstanceSignInSettings", x => x.Id);
                    table.CheckConstraint("CK_InstanceSignInSettings_SingleRow", "\"Id\" = 1");
                });

            migrationBuilder.InsertData(
                table: "InstanceSignInSettings",
                columns: new[] { "Id", "GoogleClientId", "GoogleClientSecretCipher", "UpdatedAt" },
                values: new object[] { 1, null, null, new DateTime(2026, 12, 19, 0, 0, 0, 0, DateTimeKind.Utc) });

            migrationBuilder.CreateIndex(
                name: "IX_ExternalLogins_Provider_Subject",
                table: "ExternalLogins",
                columns: new[] { "Provider", "Subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalLogins_UserId_Provider",
                table: "ExternalLogins",
                columns: new[] { "UserId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalSignInRequests_ExpiresAt",
                table: "ExternalSignInRequests",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalSignInRequests_LinkUserId",
                table: "ExternalSignInRequests",
                column: "LinkUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalSignInRequests_ResultUserId",
                table: "ExternalSignInRequests",
                column: "ResultUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalSignInRequests_StateHash",
                table: "ExternalSignInRequests",
                column: "StateHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalSignInRequests_TicketHash",
                table: "ExternalSignInRequests",
                column: "TicketHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExternalLogins");

            migrationBuilder.DropTable(
                name: "ExternalSignInRequests");

            migrationBuilder.DropTable(
                name: "InstanceSignInSettings");

            migrationBuilder.DropColumn(
                name: "HasPassword",
                table: "Users");
        }
    }
}
