using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tabormat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AiAllowSensitiveData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowSensitiveData",
                table: "InstanceAiSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.UpdateData(
                table: "InstanceAiSettings",
                keyColumn: "Id",
                keyValue: 1,
                column: "AllowSensitiveData",
                value: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllowSensitiveData",
                table: "InstanceAiSettings");
        }
    }
}
