using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ApiKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApiKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    KeyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Access = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SensitiveData = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApiKeys_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "EmailTemplates",
                columns: new[] { "Id", "AvailableVariables", "Body", "Code", "CreatedAt", "IsSystem", "Name", "Subject", "TextBody", "UpdatedAt" },
                values: new object[] { new Guid("a0000000-0000-0000-0000-000000000018"), new[] { "keyName", "access", "createdAt", "validUntil", "manageUrl", "organizerName" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{organizerName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">ve vašem Tabormatu vznikl klíč API <strong>{{keyName}}</strong> ({{createdAt}}).</p><p style=\"margin:0 0 8px 0;\">Co smí: <strong>{{access}}</strong></p><p style=\"margin:0 0 16px 0;\">Platí: <strong>{{validUntil}}</strong></p><p style=\"margin:0 0 16px 0;\">Program s tímto klíčem jedná vaším jménem. Klíč samotný e-mailem neposíláme, ukázal se jednou při založení.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{manageUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Zobrazit klíče API</a></td></tr></table><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste klíč nezaložili vy, hned ho odvolejte a změňte si heslo. Změna hesla sama klíč neodvolá.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "api_key_created", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Nový klíč API", "Tabormat – vznikl nový klíč API", "Dobrý den,\n\nve vašem Tabormatu vznikl klíč API {{keyName}} ({{createdAt}}).\n\nCo smí: {{access}}\nPlatí: {{validUntil}}\n\nProgram s tímto klíčem jedná vaším jménem. Klíč samotný e-mailem neposíláme, ukázal se jednou při založení.\n\nZobrazit klíče API:\n{{manageUrl}}\n\nPokud jste klíč nezaložili vy, hned ho odvolejte a změňte si heslo. Změna hesla sama klíč neodvolá.\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) });

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_KeyHash",
                table: "ApiKeys",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_UserId",
                table: "ApiKeys",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApiKeys");

            migrationBuilder.DeleteData(
                table: "EmailTemplates",
                keyColumn: "Id",
                keyValue: new Guid("a0000000-0000-0000-0000-000000000018"));
        }
    }
}
