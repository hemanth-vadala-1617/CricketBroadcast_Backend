using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CricketStream.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ManualScorecardAndFeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "feed_enabled",
                table: "matches",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "feed_last_sync_at",
                table: "matches",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "feed_match_id",
                table: "matches",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "feed_player_map_json",
                table: "matches",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "feed_provider",
                table: "matches",
                type: "TEXT",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "feed_status",
                table: "matches",
                type: "TEXT",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "score_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    innings_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    kind = table.Column<int>(type: "INTEGER", nullable: false),
                    player_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    runs = table.Column<int>(type: "INTEGER", nullable: false),
                    balls = table.Column<int>(type: "INTEGER", nullable: false),
                    fours = table.Column<int>(type: "INTEGER", nullable: false),
                    sixes = table.Column<int>(type: "INTEGER", nullable: false),
                    wickets = table.Column<int>(type: "INTEGER", nullable: false),
                    maidens = table.Column<int>(type: "INTEGER", nullable: false),
                    extras = table.Column<int>(type: "INTEGER", nullable: false),
                    manual_out = table.Column<bool>(type: "INTEGER", nullable: false),
                    dismissal_text = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    out_at = table.Column<long>(type: "INTEGER", nullable: true),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false),
                    updated_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_score_adjustments", x => x.id);
                    table.ForeignKey(
                        name: "fk_score_adjustments_innings_innings_id",
                        column: x => x.innings_id,
                        principalTable: "innings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_score_adjustments_innings_id_kind_player_id",
                table: "score_adjustments",
                columns: new[] { "innings_id", "kind", "player_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "score_adjustments");

            migrationBuilder.DropColumn(
                name: "feed_enabled",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "feed_last_sync_at",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "feed_match_id",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "feed_player_map_json",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "feed_provider",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "feed_status",
                table: "matches");
        }
    }
}
