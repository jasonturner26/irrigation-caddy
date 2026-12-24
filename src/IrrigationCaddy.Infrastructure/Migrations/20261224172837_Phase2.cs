using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IrrigationCaddy.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_Name",
                table: "Users");

            // Written out, because EF would copy the whole table, outside a transaction, to drop one column.
            migrationBuilder.Sql("ALTER TABLE Settings DROP COLUMN ControllerType;");

            migrationBuilder.AddColumn<string>(
                name: "PlaceName",
                table: "Settings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LitresPerMinute",
                table: "Zones",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "MillimetresPerHour",
                table: "Zones",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Type",
                table: "Zones",
                type: "TEXT",
                nullable: false,
                defaultValue: "Spray");

            migrationBuilder.AddColumn<string>(
                name: "Dashboard",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "Users",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                collation: "NOCASE");

            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                table: "Settings",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                table: "Settings",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OpenWeatherKey",
                table: "Settings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "QuickStarts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Zones = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuickStarts", x => x.Id);
                });

            // People go on signing in with their old name until they enter an email address.
            migrationBuilder.Sql("UPDATE Users SET Email = Name;");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QuickStarts");

            migrationBuilder.DropIndex(
                name: "IX_Users_Email",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LitresPerMinute",
                table: "Zones");

            migrationBuilder.DropColumn(
                name: "MillimetresPerHour",
                table: "Zones");

            migrationBuilder.DropColumn(
                name: "Type",
                table: "Zones");

            migrationBuilder.DropColumn(
                name: "Dashboard",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Email",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Latitude",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "Longitude",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "OpenWeatherKey",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "PlaceName",
                table: "Settings");

            migrationBuilder.AddColumn<string>(
                name: "ControllerType",
                table: "Settings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Name",
                table: "Users",
                column: "Name",
                unique: true);
        }
    }
}
