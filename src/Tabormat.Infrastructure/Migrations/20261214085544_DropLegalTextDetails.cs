using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DropLegalTextDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LegalTextDetails");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LegalTextDetails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EmailServiceProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    HostingProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalTextDetails", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "LegalTextDetails",
                columns: new[] { "Id", "EmailServiceProviderName", "HostingProviderName", "UpdatedAt" },
                values: new object[] { new Guid("a0000000-0000-0000-0000-000000000001"), null, null, new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc) });
        }
    }
}
