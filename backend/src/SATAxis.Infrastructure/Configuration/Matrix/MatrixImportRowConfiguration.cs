using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixImportRowConfiguration : IEntityTypeConfiguration<MatrixImportRow>
{
    public void Configure(
        EntityTypeBuilder<MatrixImportRow> builder
    )
    {
        builder.HasIndex(x => new { x.BatchId, x.RowNumber });

        builder.HasOne(x => x.MatrixImportBatch)
            .WithMany(x => x.Rows)
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixImportRow_MatrixImportBatch_BatchId");
    }
}

