using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SpotMatch.Api.Modules.Boards.Migrations
{
    /// <inheritdoc />
    public partial class InitialBoards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "boards");

            migrationBuilder.CreateTable(
                name: "boards",
                schema: "boards",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    category = table.Column<string>(type: "text", nullable: false, defaultValue: "General"),
                    match_rule = table.Column<string>(type: "text", nullable: false),
                    min_match_count = table.Column<int>(type: "integer", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    invite_code = table.Column<string>(type: "text", nullable: false),
                    require_approval = table.Column<bool>(type: "boolean", nullable: false),
                    icon_url = table.Column<string>(type: "text", nullable: true),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_boards", x => x.id);
                    table.CheckConstraint("ck_boards_invite_code_upper", "invite_code = upper(invite_code)");
                    table.CheckConstraint("ck_boards_match_rule", "match_rule IN ('Unanimous', 'Majority', 'Threshold')");
                    table.CheckConstraint("ck_boards_threshold_count", "(match_rule = 'Threshold' AND min_match_count >= 2) OR (match_rule <> 'Threshold' AND min_match_count IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "board_members",
                schema: "boards",
                columns: table => new
                {
                    board_id = table.Column<Guid>(type: "uuid", nullable: false),
                    telegram_id = table.Column<long>(type: "bigint", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false),
                    joined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_board_members", x => new { x.board_id, x.telegram_id });
                    table.CheckConstraint("ck_board_members_role", "role IN ('Admin', 'Member')");
                    table.ForeignKey(
                        name: "fk_board_members_boards_board_id",
                        column: x => x.board_id,
                        principalSchema: "boards",
                        principalTable: "boards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_board_members_telegram_id",
                schema: "boards",
                table: "board_members",
                column: "telegram_id");

            migrationBuilder.CreateIndex(
                name: "ix_boards_invite_code",
                schema: "boards",
                table: "boards",
                column: "invite_code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "board_members",
                schema: "boards");

            migrationBuilder.DropTable(
                name: "boards",
                schema: "boards");
        }
    }
}
