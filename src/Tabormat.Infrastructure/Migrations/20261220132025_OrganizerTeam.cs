using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizerTeam : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizerMembers",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    FullName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerMembers", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_OrganizerMembers_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OrganizerMembers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TeamInvitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReturningUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeamInvitations_OrganizerMembers_ReturningUserId",
                        column: x => x.ReturningUserId,
                        principalTable: "OrganizerMembers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TeamInvitations_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "EmailTemplates",
                columns: new[] { "Id", "AvailableVariables", "Body", "Code", "CreatedAt", "IsSystem", "Name", "Subject", "TextBody", "UpdatedAt" },
                values: new object[] { new Guid("a0000000-0000-0000-0000-000000000019"), new[] { "organizerName", "teamRole", "invitationLink" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{organizerName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p>Dobrý den,</p><p>Organizace <strong>{{organizerName}}</strong> vás zve do týmu. Vaše role: <strong>{{teamRole}}</strong>.</p><p>Pro přijetí pozvánky otevřete odkaz do 48 hodin. Platí jen jednou.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{invitationLink}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Přijmout pozvánku</a></td></tr></table><p>Odkaz nikomu nepřeposílejte. Pokud pozvánku nečekáte, e-mail ignorujte.</p><p>S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky.</p></td></tr></table></td></tr></table></body></html>", "team-invitation", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Pozvánka do týmu", "{{organizerName}} – pozvánka do týmu", "Dobrý den,\n\norganizace {{organizerName}} vás zve do týmu. Vaše role: {{teamRole}}.\n\nPro přijetí pozvánky otevřete odkaz do 48 hodin. Platí jen jednou.\n{{invitationLink}}\n\nOdkaz nikomu nepřeposílejte. Pokud pozvánku nečekáte, e-mail ignorujte.\n\nS pozdravem\n{{organizerName}}", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerMembers_OrganizerId",
                table: "OrganizerMembers",
                column: "OrganizerId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamInvitations_OrganizerId_Email",
                table: "TeamInvitations",
                columns: new[] { "OrganizerId", "Email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeamInvitations_ReturningUserId",
                table: "TeamInvitations",
                column: "ReturningUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamInvitations_TokenHash",
                table: "TeamInvitations",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TeamInvitations");

            migrationBuilder.DropTable(
                name: "OrganizerMembers");

            migrationBuilder.DeleteData(
                table: "EmailTemplates",
                keyColumn: "Id",
                keyValue: new Guid("a0000000-0000-0000-0000-000000000019"));
        }
    }
}
