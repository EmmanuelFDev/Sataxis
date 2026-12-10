using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixImportBatchConfiguration : IEntityTypeConfiguration<MatrixImportBatch>
{
    public void Configure(
        EntityTypeBuilder<MatrixImportBatch> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasIndex(x => x.ImportNumber).IsUnique();
        builder.HasIndex(x => new { x.MatrixId, x.MatrixGroupId });
        builder.HasIndex(x => x.MatrixGroupId);
        builder.HasIndex(x => x.TemplateId);
        builder.HasIndex(x => x.CreatedVersionId);

        builder.HasOne(x => x.MatrixGroup)
            .WithMany()
            .HasForeignKey(x => x.MatrixGroupId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixImportBatch_MatrixGroup_MatrixGroupId");

        builder.HasOne(x => x.SecurityMatrix)
            .WithMany()
            .HasForeignKey(x => new { x.MatrixId, x.MatrixGroupId })
            .HasPrincipalKey(x => new { x.Id, x.MatrixGroupId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixImportBatch_SecurityMatrix_MatrixId_MatrixGroupId");

        builder.HasOne(x => x.MatrixTemplate)
            .WithMany()
            .HasForeignKey(x => x.TemplateId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixImportBatch_MatrixTemplate_TemplateId");

        builder.HasOne(x => x.CreatedVersion)
            .WithMany()
            .HasForeignKey(x => x.CreatedVersionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixImportBatch_SecurityMatrixVersion_CreatedVersionId");
    }
}

