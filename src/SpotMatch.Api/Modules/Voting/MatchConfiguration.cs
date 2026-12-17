using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SpotMatch.Api.Modules.Voting;

internal sealed class MatchConfiguration : IEntityTypeConfiguration<Match>
{
    public void Configure(EntityTypeBuilder<Match> builder)
    {
        builder.ToTable("matches", "voting");

        builder.HasKey(x => new { x.BoardId, x.SpotId });
        builder.Property(x => x.MatchedAt).HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.BoardId, x.MatchedAt })
            .IsDescending(false, true);
    }
}
