using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class SystemParameterConfiguration : IEntityTypeConfiguration<SystemParameter>
{
    public void Configure(
        EntityTypeBuilder<SystemParameter> builder
    )
    {
        builder.Property(x => x.Key).HasMaxLength(256);
        builder.Property(x => x.ValueType).HasMaxLength(64).HasDefaultValue("String");
        builder.Property(x => x.IsSensitive).HasDefaultValue(false);
        builder.Property(x => x.Group).HasMaxLength(128).HasDefaultValue("General");
        builder.Property(x => x.IsEditable).HasDefaultValue(true);
        builder.HasIndex(x => x.Key)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
    }
}

