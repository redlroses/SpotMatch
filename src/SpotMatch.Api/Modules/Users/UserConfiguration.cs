using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SpotMatch.Api.Modules.Users;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users", "users");
        builder.HasKey(x => x.TelegramId);

        builder.Property(x => x.TelegramId).ValueGeneratedNever();
        builder.Property(x => x.Username).HasColumnType("text");
        builder.Property(x => x.FirstName).HasColumnType("text").IsRequired();
        builder.Property(x => x.LastName).HasColumnType("text");
        builder.Property(x => x.PhotoUrl).HasColumnType("text");
        builder.Property(x => x.LanguageCode).HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.UpdatedAt).HasDefaultValueSql("now()").IsRequired();
    }
}
