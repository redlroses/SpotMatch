using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SpotMatch.Api.Modules.Spots;

internal sealed class SpotConfiguration : IEntityTypeConfiguration<Spot>
{
    public void Configure(EntityTypeBuilder<Spot> builder)
    {
        builder.ToTable("spots", "spots", table =>
        {
            table.HasCheckConstraint(
                "ck_spots_status",
                "status IN ('PendingEnrichment', 'PendingApproval', 'Approved', 'Rejected')");

            table.HasCheckConstraint(
                "ck_spots_price_tier",
                "price_tier IS NULL OR price_tier BETWEEN 1 AND 4");

            table.HasCheckConstraint(
                "ck_spots_latitude",
                "latitude IS NULL OR latitude BETWEEN -90 AND 90");

            table.HasCheckConstraint(
                "ck_spots_longitude",
                "longitude IS NULL OR longitude BETWEEN -180 AND 180");

            table.HasCheckConstraint(
                "ck_spots_coordinates_pair",
                "(latitude IS NULL) = (longitude IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Title).HasColumnType("text").IsRequired();
        builder.Property(x => x.LocationLabel).HasColumnType("text");
        builder.Property(x => x.Category).HasColumnType("text");
        builder.Property(x => x.BriefDescription).HasColumnType("text").IsRequired();
        builder.Property(x => x.DetailedDescription).HasColumnType("text");
        builder.Property(x => x.Tags).HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]").IsRequired();
        builder.Property(x => x.SourceUrl).HasColumnType("text");
        builder.Property(x => x.SearchName).HasColumnType("text");
        builder.Property(x => x.PhotoKeys).HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]").IsRequired();
        builder.Property(x => x.Metadata).HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb").IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasColumnType("text").IsRequired();
        builder.Property(x => x.EnrichmentError).HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.UpdatedAt).HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.Version).IsRowVersion();

        builder.HasIndex(x => x.Tags).HasMethod("gin");

        builder.HasIndex(x => new { x.BoardId, x.CreatedAt, x.Id })
            .HasDatabaseName("ix_spots_board_approved")
            .IsDescending(false, true, true)
            .HasFilter("status = 'Approved'");

        builder.HasIndex(x => new { x.BoardId, x.Status })
            .HasDatabaseName("ix_spots_board_pending")
            .HasFilter("status IN ('PendingEnrichment', 'PendingApproval')");
    }
}
