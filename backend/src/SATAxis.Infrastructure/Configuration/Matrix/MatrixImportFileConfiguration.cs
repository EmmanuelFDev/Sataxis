using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixImportFileConfiguration : IEntityTypeConfiguration<MatrixImportFile>
{
    public void Configure(
        EntityTypeBuilder<MatrixImportFile> builder
    )
    {
        builder.HasIndex(x => x.BatchId);

        builder.HasOne(x => x.MatrixImportBatch)
            .WithMany(x => x.Files)
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixImportFile_MatrixImportBatch_BatchId");
    }
}

