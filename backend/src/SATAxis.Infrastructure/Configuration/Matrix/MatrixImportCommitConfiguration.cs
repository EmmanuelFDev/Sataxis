using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixImportCommitConfiguration : IEntityTypeConfiguration<MatrixImportCommit>
{
    public void Configure(
        EntityTypeBuilder<MatrixImportCommit> builder
    )
    {
        builder.HasIndex(x => x.BatchId).IsUnique();
        builder.HasIndex(x => x.SecurityMatrixId);
        builder.HasIndex(x => x.SecurityMatrixVersionId);

        builder.HasOne(x => x.MatrixImportBatch)
            .WithOne(x => x.Commit)
            .HasForeignKey<MatrixImportCommit>(x => x.BatchId)
            .OnDelete(DeleteBehavior.NoAction)
            .IsRequired()
            .HasConstraintName("FK_MatrixImportCommit_MatrixImportBatch_BatchId");

        builder.HasOne(x => x.SecurityMatrix)
            .WithMany()
            .HasForeignKey(x => x.SecurityMatrixId)
            .OnDelete(DeleteBehavior.NoAction)
            .IsRequired()
            .HasConstraintName("FK_MatrixImportCommit_SecurityMatrix_SecurityMatrixId");

        builder.HasOne(x => x.SecurityMatrixVersion)
            .WithMany()
            .HasForeignKey(x => x.SecurityMatrixVersionId)
            .OnDelete(DeleteBehavior.NoAction)
            .IsRequired()
            .HasConstraintName("FK_MatrixImportCommit_SecurityMatrixVersion_SecurityMatrixVersionId");
    }
}

