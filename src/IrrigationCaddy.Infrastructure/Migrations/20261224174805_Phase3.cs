using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IrrigationCaddy.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase3 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Covered",
                table: "Zones",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<double>(
                name: "OwnWindLimit",
                table: "Zones",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WindRule",
                table: "Zones",
                type: "TEXT",
                nullable: false,
                defaultValue: "Usual");

            migrationBuilder.AddColumn<string>(
                name: "Alerts",
                table: "Users",
                type: "TEXT",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "Delivery",
                table: "Settings",
                type: "TEXT",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<DateTime>(
                name: "ProgramsCheckedAtUtc",
                table: "Settings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProgramsPausedUntilUtc",
                table: "Settings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Rules",
                table: "Settings",
                type: "TEXT",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "ProgramName",
                table: "Runs",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProgramRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProgramId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProgramName = table.Column<string>(type: "TEXT", nullable: false),
                    PlannedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    GiveUpAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ByHand = table.Column<bool>(type: "INTEGER", nullable: false),
                    IgnoresWeather = table.Column<bool>(type: "INTEGER", nullable: false),
                    State = table.Column<string>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", nullable: true),
                    Zones = table.Column<string>(type: "TEXT", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EndedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgramRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Programs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    Zones = table.Column<string>(type: "TEXT", nullable: false),
                    Days = table.Column<string>(type: "TEXT", nullable: false),
                    Parity = table.Column<string>(type: "TEXT", nullable: false),
                    EveryNDays = table.Column<int>(type: "INTEGER", nullable: false),
                    CountFrom = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    StartTimes = table.Column<string>(type: "TEXT", nullable: false),
                    From = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Until = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    PausedUntil = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    KeepTryingUntil = table.Column<TimeOnly>(type: "TEXT", nullable: false),
                    UseWeather = table.Column<bool>(type: "INTEGER", nullable: false),
                    RestSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    SplitMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    SoakMinutes = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Programs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProgramRuns_PlannedAtUtc",
                table: "ProgramRuns",
                column: "PlannedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ProgramRuns_ProgramId_PlannedAtUtc",
                table: "ProgramRuns",
                columns: new[] { "ProgramId", "PlannedAtUtc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProgramRuns_State",
                table: "ProgramRuns",
                column: "State");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProgramRuns");

            migrationBuilder.DropTable(
                name: "Programs");

            migrationBuilder.DropColumn(
                name: "Covered",
                table: "Zones");

            migrationBuilder.DropColumn(
                name: "OwnWindLimit",
                table: "Zones");

            migrationBuilder.DropColumn(
                name: "WindRule",
                table: "Zones");

            migrationBuilder.DropColumn(
                name: "Alerts",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Delivery",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ProgramsCheckedAtUtc",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ProgramsPausedUntilUtc",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "Rules",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "ProgramName",
                table: "Runs");
        }
    }
}
