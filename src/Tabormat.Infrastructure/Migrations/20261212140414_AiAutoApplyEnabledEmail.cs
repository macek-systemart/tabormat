using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiAutoApplyEnabledEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "EmailTemplates",
                columns: new[] { "Id", "AvailableVariables", "Body", "Code", "CreatedAt", "IsSystem", "Name", "Subject", "TextBody", "UpdatedAt" },
                values: new object[] { new Guid("a0000000-0000-0000-0000-000000000017"), new[] { "enabledAt", "settingsUrl", "organizerName" }, "<!DOCTYPE html><html lang=\"cs\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\"><title>{{organizerName}}</title></head><body style=\"margin:0;padding:0;background-color:#f4f5f7;font-family:Arial,Helvetica,sans-serif;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"background-color:#f4f5f7;\"><tr><td align=\"center\" style=\"padding:24px 16px;\"><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\" style=\"max-width:600px;width:100%;background-color:#ffffff;border-radius:8px;overflow:hidden;\"><tr><td style=\"background-color:#1e3a5f;padding:24px 32px;text-align:center;\"><h1 style=\"margin:0;color:#ffffff;font-size:20px;font-weight:700;line-height:1.4;\">{{organizerName}}</h1></td></tr><tr><td style=\"padding:32px;color:#1a1a1a;font-size:15px;line-height:1.6;\"><p style=\"margin:0 0 16px 0;\">Dobrý den,</p><p style=\"margin:0 0 16px 0;\">ve vašem Tabormatu se zapnulo <strong>automatické použití návrhů AI</strong> ({{enabledAt}}).</p><p style=\"margin:0 0 16px 0;\">Návrh AI asistenta, který mění jen texty a ve kterém kontrola nenašla nic podezřelého, se od teď použije bez vašeho kliknutí a k rodičům a na veřejnou stránku akce se dostane bez kontroly člověka. Ceny, čísla, data, platby a návrhy s varováním dál čekají na vás.</p><table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 auto 16px auto;\"><tr><td align=\"center\" style=\"background-color:#1e3a5f;border-radius:6px;\"><a href=\"{{settingsUrl}}\" style=\"display:inline-block;padding:12px 24px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;\">Otevřít nastavení AI asistenta</a></td></tr></table><p style=\"margin:0 0 8px 0;color:#6b7280;font-size:13px;\">Pokud jste to nezapnuli vy, vypněte to hned v nastavení AI asistenta a změňte si heslo. Tento e-mail chodí při každém zapnutí.</p><p style=\"margin:0;\">S pozdravem</p></td></tr><tr><td style=\"background-color:#f8f9fa;padding:24px 32px;border-top:1px solid #e5e7eb;\"><p style=\"margin:0;color:#6b7280;font-size:13px;line-height:1.5;text-align:center;\">Tento e-mail byl odeslán automaticky systémem Tabormat.</p></td></tr></table></td></tr></table></body></html>", "ai_auto_apply_enabled", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), true, "Zapnuté automatické použití návrhů AI", "Tabormat – návrhy AI se teď použijí automaticky", "Dobrý den,\n\nve vašem Tabormatu se zapnulo automatické použití návrhů AI ({{enabledAt}}).\n\nNávrh AI asistenta, který mění jen texty a ve kterém kontrola nenašla nic podezřelého, se od teď použije bez vašeho kliknutí a k rodičům a na veřejnou stránku akce se dostane bez kontroly člověka. Ceny, čísla, data, platby a návrhy s varováním dál čekají na vás.\n\nOtevřít nastavení AI asistenta:\n{{settingsUrl}}\n\nPokud jste to nezapnuli vy, vypněte to hned v nastavení AI asistenta a změňte si heslo. Tento e-mail chodí při každém zapnutí.\n\nS pozdravem\nTabormat", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "EmailTemplates",
                keyColumn: "Id",
                keyValue: new Guid("a0000000-0000-0000-0000-000000000017"));
        }
    }
}
