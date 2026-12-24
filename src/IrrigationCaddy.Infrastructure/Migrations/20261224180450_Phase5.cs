using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace IrrigationCaddy.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase5 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Ground",
                table: "Zones",
                type: "TEXT",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<bool>(
                name: "Rehearsal",
                table: "Programs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Seasonal",
                table: "Programs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Ground",
                table: "Zones");

            migrationBuilder.DropColumn(
                name: "Rehearsal",
                table: "Programs");

            migrationBuilder.DropColumn(
                name: "Seasonal",
                table: "Programs");
        }
    }
}
