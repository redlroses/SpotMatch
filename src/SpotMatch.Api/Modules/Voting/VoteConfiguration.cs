using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SpotMatch.Api.Modules.Voting;

internal sealed class VoteConfiguration : IEntityTypeConfiguration<Vote>
{
    public void Configure(EntityTypeBuilder<Vote> builder)
    {
        builder.ToTable("votes", "voting", table =>
        {
            table.HasCheckConstraint("ck_votes_value", "vote IN ('yes', 'no', 'maybe')");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.VoteValue)
            .HasColumnName("vote")
            .HasConversion(
                v => v.ToString().ToLowerInvariant(),
                s => Enum.Parse<VoteValue>(s, true))
            .HasColumnType("text")
            .IsRequired();
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.UpdatedAt).HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.BoardId, x.TelegramId, x.SpotId }).IsUnique();
        builder.HasIndex(x => new { x.BoardId, x.SpotId });
    }
}
