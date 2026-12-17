using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SpotMatch.Api.Modules.Boards;

internal sealed class BoardConfiguration : IEntityTypeConfiguration<Board>
{
    public void Configure(EntityTypeBuilder<Board> builder)
    {
        builder.ToTable("boards", "boards", table =>
        {
            table.HasCheckConstraint(
                "ck_boards_match_rule",
                "match_rule IN ('Unanimous', 'Majority', 'Threshold')");

            table.HasCheckConstraint(
                "ck_boards_threshold_count",
                "(match_rule = 'Threshold' AND min_match_count >= 2) OR (match_rule <> 'Threshold' AND min_match_count IS NULL)");

            table.HasCheckConstraint(
                "ck_boards_invite_code_upper",
                "invite_code = upper(invite_code)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Name).HasColumnType("text").IsRequired();
        builder.Property(x => x.Description).HasColumnType("text");
        builder.Property(x => x.Category).HasColumnType("text").HasDefaultValue("General").IsRequired();
        builder.Property(x => x.MatchRule).HasConversion<string>().HasColumnType("text").IsRequired();
        builder.Property(x => x.InviteCode).HasColumnType("text").IsRequired();
        builder.Property(x => x.IconUrl).HasColumnType("text");
        builder.Property(x => x.IsArchived).HasDefaultValue(false).IsRequired();
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.UpdatedAt).HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.Version).IsRowVersion();

        builder.HasIndex(x => x.InviteCode).IsUnique();

        builder.HasMany(x => x.Members)
            .WithOne()
            .HasForeignKey(x => x.BoardId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
