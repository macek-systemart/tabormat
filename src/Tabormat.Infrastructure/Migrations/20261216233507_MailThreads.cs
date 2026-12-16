using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Tabormat.Infrastructure.Data;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MailThreads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ThreadKey",
                table: "InboundEmails",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "AttachmentNames",
                table: "ApplicationEmailLogs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BodyText",
                table: "ApplicationEmailLogs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ThreadKey",
                table: "ApplicationEmailLogs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_InboundEmails_OrganizerId_ThreadKey",
                table: "InboundEmails",
                columns: new[] { "OrganizerId", "ThreadKey" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationEmailLogs_ThreadKey",
                table: "ApplicationEmailLogs",
                column: "ThreadKey");

            migrationBuilder.Sql(MailThreadBackfill.Sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InboundEmails_OrganizerId_ThreadKey",
                table: "InboundEmails");

            migrationBuilder.DropIndex(
                name: "IX_ApplicationEmailLogs_ThreadKey",
                table: "ApplicationEmailLogs");

            migrationBuilder.DropColumn(
                name: "ThreadKey",
                table: "InboundEmails");

            migrationBuilder.DropColumn(
                name: "AttachmentNames",
                table: "ApplicationEmailLogs");

            migrationBuilder.DropColumn(
                name: "BodyText",
                table: "ApplicationEmailLogs");

            migrationBuilder.DropColumn(
                name: "ThreadKey",
                table: "ApplicationEmailLogs");
        }
    }
}
