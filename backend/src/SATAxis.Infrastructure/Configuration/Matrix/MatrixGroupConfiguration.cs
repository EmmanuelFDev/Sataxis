using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixGroupConfiguration : IEntityTypeConfiguration<MatrixGroup>
{
    public void Configure(
        EntityTypeBuilder<MatrixGroup> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(120);
        builder.Property(x => x.Name).HasMaxLength(240);
        builder.Property(x => x.Description).HasDefaultValue(string.Empty);
        builder.Property(x => x.SortOrder).HasDefaultValue(0);
        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => x.Name);
    }
}

