using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CricketStream.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SeriesSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "kind",
                table: "tournaments",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "series_matches",
                table: "tournaments",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "series_team_a_id",
                table: "tournaments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "series_team_b_id",
                table: "tournaments",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "series_match_number",
                table: "matches",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "kind",
                table: "tournaments");

            migrationBuilder.DropColumn(
                name: "series_matches",
                table: "tournaments");

            migrationBuilder.DropColumn(
                name: "series_team_a_id",
                table: "tournaments");

            migrationBuilder.DropColumn(
                name: "series_team_b_id",
                table: "tournaments");

            migrationBuilder.DropColumn(
                name: "series_match_number",
                table: "matches");
        }
    }
}
