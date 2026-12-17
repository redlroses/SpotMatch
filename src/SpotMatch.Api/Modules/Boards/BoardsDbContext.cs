using Microsoft.EntityFrameworkCore;

namespace SpotMatch.Api.Modules.Boards;

public sealed class BoardsDbContext(DbContextOptions<BoardsDbContext> options) : DbContext(options)
{
    public DbSet<Board> Boards => Set<Board>();
    public DbSet<BoardMember> BoardMembers => Set<BoardMember>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("boards");
        modelBuilder.ApplyConfiguration(new BoardConfiguration());
        modelBuilder.ApplyConfiguration(new BoardMemberConfiguration());
    }
}
