using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ConsentSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DataProcessingConsentText",
                table: "ApplicationConsents",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DataProcessingConsentVersion",
                table: "ApplicationConsents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "OrganizerPrivacyPolicyConsentText",
                table: "ApplicationConsents",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrganizerPrivacyPolicyConsentTextVersion",
                table: "ApplicationConsents",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DataProcessingConsentText",
                table: "ApplicationConsents");

            migrationBuilder.DropColumn(
                name: "DataProcessingConsentVersion",
                table: "ApplicationConsents");

            migrationBuilder.DropColumn(
                name: "OrganizerPrivacyPolicyConsentText",
                table: "ApplicationConsents");

            migrationBuilder.DropColumn(
                name: "OrganizerPrivacyPolicyConsentTextVersion",
                table: "ApplicationConsents");
        }
    }
}
