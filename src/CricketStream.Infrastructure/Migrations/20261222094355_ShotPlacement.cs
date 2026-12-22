using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CricketStream.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ShotPlacement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "pitch_x",
                table: "balls",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pitch_y",
                table: "balls",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "shot_x",
                table: "balls",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "shot_y",
                table: "balls",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "pitch_x",
                table: "balls");

            migrationBuilder.DropColumn(
                name: "pitch_y",
                table: "balls");

            migrationBuilder.DropColumn(
                name: "shot_x",
                table: "balls");

            migrationBuilder.DropColumn(
                name: "shot_y",
                table: "balls");
        }
    }
}
