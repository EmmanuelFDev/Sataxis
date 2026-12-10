using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixImportWarningConfiguration : IEntityTypeConfiguration<MatrixImportWarning>
{
    public void Configure(
        EntityTypeBuilder<MatrixImportWarning> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(128);
        builder.HasIndex(x => x.BatchId);

        builder.HasOne(x => x.MatrixImportBatch)
            .WithMany(x => x.Warnings)
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixImportWarning_MatrixImportBatch_BatchId");
    }
}

