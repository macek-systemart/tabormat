using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FamilyAndCampMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CustomPosterPath",
                table: "Camps",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactFingerprint",
                table: "ApplicationEmailLogs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MailTarget",
                table: "ApplicationEmailLogs",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Account");

            migrationBuilder.CreateTable(
                name: "CampParentInfoAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    StoragePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampParentInfoAttachments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampParentInfoAttachments_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CampPhotos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    FilePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CampPhotos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CampPhotos_Camps_CampId",
                        column: x => x.CampId,
                        principalTable: "Camps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                INSERT INTO "CampPhotos" ("Id", "CampId", "SortOrder", "FilePath")
                SELECT gen_random_uuid(), "Id", 0, "PhotoPath"
                FROM "Camps"
                WHERE "PhotoPath" IS NOT NULL AND "PhotoPath" <> '';
                """);

            migrationBuilder.CreateTable(
                name: "ChildProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    LastName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DateOfBirth = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Gender = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Nationality = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChildProfiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChildProfiles_Users_ParentId",
                        column: x => x.ParentId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ParentProfiles",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    LastName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Relationship = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    PrefillGuardian = table.Column<bool>(type: "boolean", nullable: false),
                    ContactEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    CopyToAccount = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ParentProfiles", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_ParentProfiles_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChildProfileLinks",
                columns: table => new
                {
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChildProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceApplicationId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChildProfileLinks", x => x.ApplicationId);
                    table.ForeignKey(
                        name: "FK_ChildProfileLinks_Applications_ApplicationId",
                        column: x => x.ApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChildProfileLinks_Applications_SourceApplicationId",
                        column: x => x.SourceApplicationId,
                        principalTable: "Applications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ChildProfileLinks_ChildProfiles_ChildProfileId",
                        column: x => x.ChildProfileId,
                        principalTable: "ChildProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CampParentInfoAttachments_CampId_CreatedAt",
                table: "CampParentInfoAttachments",
                columns: new[] { "CampId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CampPhotos_CampId_SortOrder",
                table: "CampPhotos",
                columns: new[] { "CampId", "SortOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChildProfileLinks_ChildProfileId",
                table: "ChildProfileLinks",
                column: "ChildProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ChildProfileLinks_SourceApplicationId",
                table: "ChildProfileLinks",
                column: "SourceApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChildProfiles_ParentId",
                table: "ChildProfiles",
                column: "ParentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CampParentInfoAttachments");

            migrationBuilder.DropTable(
                name: "CampPhotos");

            migrationBuilder.DropTable(
                name: "ChildProfileLinks");

            migrationBuilder.DropTable(
                name: "ParentProfiles");

            migrationBuilder.DropTable(
                name: "ChildProfiles");

            migrationBuilder.DropColumn(
                name: "CustomPosterPath",
                table: "Camps");

            migrationBuilder.DropColumn(
                name: "ContactFingerprint",
                table: "ApplicationEmailLogs");

            migrationBuilder.DropColumn(
                name: "MailTarget",
                table: "ApplicationEmailLogs");
        }
    }
}
