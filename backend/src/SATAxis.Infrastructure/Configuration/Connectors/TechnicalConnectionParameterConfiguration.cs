using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class TechnicalConnectionParameterConfiguration : IEntityTypeConfiguration<TechnicalConnectionParameter>
{
    public void Configure(
        EntityTypeBuilder<TechnicalConnectionParameter> builder
    )
    {
        builder.ToTable("TechnicalConnectionParameter");
        builder.Property(x => x.Key).HasMaxLength(256);
        builder.Property(x => x.ValueType).HasMaxLength(64);
        builder.HasOne(x => x.TechnicalConnection)
            .WithMany(x => x.Parameters)
            .HasForeignKey(x => x.TechnicalConnectionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_TechnicalConnectionParameter_TechnicalConnection");
        builder.HasIndex(x => new { x.TechnicalConnectionId, x.Key })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
    }
}
