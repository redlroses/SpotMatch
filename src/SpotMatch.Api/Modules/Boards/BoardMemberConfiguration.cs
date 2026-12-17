using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SpotMatch.Api.Modules.Boards;

internal sealed class BoardMemberConfiguration : IEntityTypeConfiguration<BoardMember>
{
    public void Configure(EntityTypeBuilder<BoardMember> builder)
    {
        builder.ToTable("board_members", "boards", table =>
        {
            table.HasCheckConstraint(
                "ck_board_members_role",
                "role IN ('Admin', 'Member')");
        });

        builder.HasKey(x => new { x.BoardId, x.TelegramId });
        builder.Property(x => x.Role).HasConversion<string>().HasColumnType("text").IsRequired();
        builder.Property(x => x.JoinedAt).HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => x.TelegramId);
    }
}
