using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class AccessReconciliationRunConfiguration : IEntityTypeConfiguration<AccessReconciliationRun>
{
    public void Configure(
        EntityTypeBuilder<AccessReconciliationRun> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_AccessReconciliationRun_MatrixRequiredForVersion",
            "[SecurityMatrixVersionId] IS NULL OR [SecurityMatrixId] IS NOT NULL"));
        builder.HasIndex(x => x.RunNumber).IsUnique();
        builder.HasIndex(x => x.SecurityMatrixId);
        builder.HasIndex(x => new { x.SecurityMatrixVersionId, x.SecurityMatrixId });
        builder.HasIndex(x => x.ConnectorRunId);
        builder.HasOne(x => x.SecurityMatrix)
            .WithMany()
            .HasForeignKey(x => x.SecurityMatrixId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationRun_SecurityMatrix_SecurityMatrixId");
        builder.HasOne(x => x.SecurityMatrixVersion)
            .WithMany()
            .HasForeignKey(x => new { x.SecurityMatrixVersionId, x.SecurityMatrixId })
            .HasPrincipalKey(x => new { x.Id, x.SecurityMatrixId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationRun_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId");
        builder.HasOne(x => x.ConnectorRun)
            .WithMany(x => x.AccessReconciliationRuns)
            .HasForeignKey(x => x.ConnectorRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationRun_ConnectorRun");
    }
}

