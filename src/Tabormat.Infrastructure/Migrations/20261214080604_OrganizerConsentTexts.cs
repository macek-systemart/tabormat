using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OrganizerConsentTexts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizerConsentTexts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizerId = table.Column<Guid>(type: "uuid", nullable: false),
                    DataProcessingText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    DataProcessingVersion = table.Column<int>(type: "integer", nullable: false),
                    PrivacyPolicyConsentText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    PrivacyPolicyConsentVersion = table.Column<int>(type: "integer", nullable: false),
                    SelfDepartureText = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    SelfDepartureVersion = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizerConsentTexts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizerConsentTexts_Organizers_OrganizerId",
                        column: x => x.OrganizerId,
                        principalTable: "Organizers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizerConsentTexts_OrganizerId",
                table: "OrganizerConsentTexts",
                column: "OrganizerId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrganizerConsentTexts");
        }
    }
}
