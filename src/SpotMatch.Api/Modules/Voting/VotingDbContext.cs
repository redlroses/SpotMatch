using Microsoft.EntityFrameworkCore;

namespace SpotMatch.Api.Modules.Voting;

public sealed class VotingDbContext(DbContextOptions<VotingDbContext> options) : DbContext(options)
{
    public DbSet<Vote> Votes => Set<Vote>();
    public DbSet<Match> Matches => Set<Match>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("voting");
        modelBuilder.ApplyConfiguration(new VoteConfiguration());
        modelBuilder.ApplyConfiguration(new MatchConfiguration());
    }
}
