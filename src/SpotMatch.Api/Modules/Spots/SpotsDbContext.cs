using Microsoft.EntityFrameworkCore;

namespace SpotMatch.Api.Modules.Spots;

public sealed class SpotsDbContext(DbContextOptions<SpotsDbContext> options) : DbContext(options)
{
    public DbSet<Spot> Spots => Set<Spot>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("spots");
        modelBuilder.ApplyConfiguration(new SpotConfiguration());
    }
}
