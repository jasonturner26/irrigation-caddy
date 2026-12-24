using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IrrigationCaddy.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase4 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "Settings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SummarizedUpTo",
                table: "Settings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "WaterPrice",
                table: "Settings",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WaitsForWeather",
                table: "ProgramRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "Weather",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Low = table.Column<double>(type: "REAL", nullable: false),
                    High = table.Column<double>(type: "REAL", nullable: false),
                    Rain = table.Column<double>(type: "REAL", nullable: false),
                    Wind = table.Column<double>(type: "REAL", nullable: false),
                    Gust = table.Column<double>(type: "REAL", nullable: true),
                    Evapotranspiration = table.Column<double>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Weather", x => x.Date);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Weather");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "SummarizedUpTo",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "WaterPrice",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "WaitsForWeather",
                table: "ProgramRuns");
        }
    }
}
