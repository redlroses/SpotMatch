using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SpotMatch.Api.Modules.Spots.Migrations
{
    /// <inheritdoc />
    public partial class InitialSpots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "spots");

            migrationBuilder.CreateTable(
                name: "spots",
                schema: "spots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    board_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    location_label = table.Column<string>(type: "text", nullable: true),
                    category = table.Column<string>(type: "text", nullable: true),
                    price_tier = table.Column<short>(type: "smallint", nullable: true),
                    brief_description = table.Column<string>(type: "text", nullable: false),
                    detailed_description = table.Column<string>(type: "text", nullable: true),
                    tags = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    source_url = table.Column<string>(type: "text", nullable: true),
                    latitude = table.Column<double>(type: "double precision", nullable: true),
                    longitude = table.Column<double>(type: "double precision", nullable: true),
                    search_name = table.Column<string>(type: "text", nullable: true),
                    photo_keys = table.Column<string[]>(type: "text[]", nullable: false, defaultValueSql: "'{}'::text[]"),
                    metadata = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    status = table.Column<string>(type: "text", nullable: false),
                    enrichment_error = table.Column<string>(type: "text", nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    approved_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_spots", x => x.id);
                    table.CheckConstraint("ck_spots_coordinates_pair", "(latitude IS NULL) = (longitude IS NULL)");
                    table.CheckConstraint("ck_spots_latitude", "latitude IS NULL OR latitude BETWEEN -90 AND 90");
                    table.CheckConstraint("ck_spots_longitude", "longitude IS NULL OR longitude BETWEEN -180 AND 180");
                    table.CheckConstraint("ck_spots_price_tier", "price_tier IS NULL OR price_tier BETWEEN 1 AND 4");
                    table.CheckConstraint("ck_spots_status", "status IN ('PendingEnrichment', 'PendingApproval', 'Approved', 'Rejected')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_spots_board_approved",
                schema: "spots",
                table: "spots",
                columns: new[] { "board_id", "created_at", "id" },
                descending: new[] { false, true, true },
                filter: "status = 'Approved'");

            migrationBuilder.CreateIndex(
                name: "ix_spots_board_pending",
                schema: "spots",
                table: "spots",
                columns: new[] { "board_id", "status" },
                filter: "status IN ('PendingEnrichment', 'PendingApproval')");

            migrationBuilder.CreateIndex(
                name: "ix_spots_tags",
                schema: "spots",
                table: "spots",
                column: "tags")
                .Annotation("Npgsql:IndexMethod", "gin");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "spots",
                schema: "spots");
        }
    }
}
