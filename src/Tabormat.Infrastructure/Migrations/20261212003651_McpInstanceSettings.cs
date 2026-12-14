using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class McpInstanceSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AppliedAutomatically",
                table: "McpProposals",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "InstanceAiSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    McpEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AutoApplyProposals = table.Column<bool>(type: "boolean", nullable: false),
                    AutoApplyChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AutoApplyChangedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InstanceAiSettings", x => x.Id);
                    table.CheckConstraint("CK_InstanceAiSettings_SingleRow", "\"Id\" = 1");
                    table.ForeignKey(
                        name: "FK_InstanceAiSettings_Users_AutoApplyChangedByUserId",
                        column: x => x.AutoApplyChangedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "McpToolSettings",
                columns: table => new
                {
                    ToolName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpToolSettings", x => x.ToolName);
                    table.ForeignKey(
                        name: "FK_McpToolSettings_Users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.InsertData(
                table: "InstanceAiSettings",
                columns: new[] { "Id", "AutoApplyChangedAt", "AutoApplyChangedByUserId", "AutoApplyProposals", "McpEnabled", "UpdatedAt" },
                values: new object[] { 1, null, null, false, true, new DateTime(2026, 12, 12, 0, 0, 0, 0, DateTimeKind.Utc) });

            migrationBuilder.CreateIndex(
                name: "IX_InstanceAiSettings_AutoApplyChangedByUserId",
                table: "InstanceAiSettings",
                column: "AutoApplyChangedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_McpToolSettings_UpdatedByUserId",
                table: "McpToolSettings",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InstanceAiSettings");

            migrationBuilder.DropTable(
                name: "McpToolSettings");

            migrationBuilder.DropColumn(
                name: "AppliedAutomatically",
                table: "McpProposals");
        }
    }
}
