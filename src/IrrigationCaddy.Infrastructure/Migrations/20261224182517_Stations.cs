using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IrrigationCaddy.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Stations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Stations",
                table: "Settings",
                type: "TEXT",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.CreateTable(
                name: "StationHours",
                columns: table => new
                {
                    StartUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Rain = table.Column<double>(type: "REAL", nullable: false),
                    RainCounter = table.Column<double>(type: "REAL", nullable: true),
                    Wind = table.Column<double>(type: "REAL", nullable: true),
                    Gust = table.Column<double>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StationHours", x => x.StartUtc);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StationHours");

            migrationBuilder.DropColumn(
                name: "Stations",
                table: "Settings");
        }
    }
}
