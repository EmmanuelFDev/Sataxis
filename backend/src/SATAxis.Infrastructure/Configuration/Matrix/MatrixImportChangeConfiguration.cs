using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixImportChangeConfiguration : IEntityTypeConfiguration<MatrixImportChange>
{
    public void Configure(
        EntityTypeBuilder<MatrixImportChange> builder
    )
    {
        builder.HasIndex(x => x.BatchId);
        builder.HasIndex(x => x.PreviousVersionId);
        builder.HasIndex(x => x.NewVersionId);
        builder.HasIndex(x => new { x.SecurityMatrixId, x.NewVersionId });

        builder.HasOne(x => x.MatrixImportBatch)
            .WithMany(x => x.Changes)
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.NoAction)
            .IsRequired()
            .HasConstraintName("FK_MatrixImportChange_MatrixImportBatch_BatchId");

        builder.HasOne(x => x.SecurityMatrix)
            .WithMany()
            .HasForeignKey(x => x.SecurityMatrixId)
            .OnDelete(DeleteBehavior.NoAction)
            .IsRequired()
            .HasConstraintName("FK_MatrixImportChange_SecurityMatrix_SecurityMatrixId");

        builder.HasOne(x => x.PreviousVersion)
            .WithMany()
            .HasForeignKey(x => x.PreviousVersionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixImportChange_SecurityMatrixVersion_PreviousVersionId");

        builder.HasOne(x => x.NewVersion)
            .WithMany()
            .HasForeignKey(x => x.NewVersionId)
            .OnDelete(DeleteBehavior.NoAction)
            .IsRequired()
            .HasConstraintName("FK_MatrixImportChange_SecurityMatrixVersion_NewVersionId");
    }
}

