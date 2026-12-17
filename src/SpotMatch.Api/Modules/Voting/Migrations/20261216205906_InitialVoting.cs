using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SpotMatch.Api.Modules.Voting.Migrations
{
    /// <inheritdoc />
    public partial class InitialVoting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "voting");

            migrationBuilder.CreateTable(
                name: "matches",
                schema: "voting",
                columns: table => new
                {
                    board_id = table.Column<Guid>(type: "uuid", nullable: false),
                    spot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    matched_votes_count = table.Column<int>(type: "integer", nullable: false),
                    matched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_matches", x => new { x.board_id, x.spot_id });
                });

            migrationBuilder.CreateTable(
                name: "votes",
                schema: "voting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    board_id = table.Column<Guid>(type: "uuid", nullable: false),
                    spot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    telegram_id = table.Column<long>(type: "bigint", nullable: false),
                    vote = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_votes", x => x.id);
                    table.CheckConstraint("ck_votes_value", "vote IN ('yes', 'no', 'maybe')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_matches_board_id_matched_at",
                schema: "voting",
                table: "matches",
                columns: new[] { "board_id", "matched_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_votes_board_id_spot_id",
                schema: "voting",
                table: "votes",
                columns: new[] { "board_id", "spot_id" });

            migrationBuilder.CreateIndex(
                name: "ix_votes_board_id_telegram_id_spot_id",
                schema: "voting",
                table: "votes",
                columns: new[] { "board_id", "telegram_id", "spot_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "matches",
                schema: "voting");

            migrationBuilder.DropTable(
                name: "votes",
                schema: "voting");
        }
    }
}
