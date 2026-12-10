using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class TechnicalConnectionConfiguration : IEntityTypeConfiguration<TechnicalConnection>
{
    public void Configure(
        EntityTypeBuilder<TechnicalConnection> builder
    )
    {
        builder.Property(x => x.Type).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(180);
        builder.ToTable("TechnicalConnection");
        builder.HasIndex(x => x.Code).IsUnique();
        builder.Property(x => x.CreationPending).HasDefaultValue(false);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany(x => x.TechnicalConnections)
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_TechnicalConnection_TechnicalPlatform");
    }
}
