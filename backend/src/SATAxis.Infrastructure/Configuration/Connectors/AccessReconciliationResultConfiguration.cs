using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class AccessReconciliationResultConfiguration : IEntityTypeConfiguration<AccessReconciliationResult>
{
    public void Configure(
        EntityTypeBuilder<AccessReconciliationResult> builder
    )
    {
        builder.Property(x => x.ResultType).HasMaxLength(64);
        builder.Property(x => x.Severity).HasMaxLength(32);
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_AccessReconciliationResult_SingleTarget",
            "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL"));
        builder.HasIndex(x => x.AccessReconciliationRunId);
        builder.HasIndex(x => x.PersonId);
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder.HasIndex(x => x.SecurityMatrixRowId);
        builder.HasIndex(x => x.DetectedTechnicalAccessId);
        builder.HasOne(x => x.AccessReconciliationRun)
            .WithMany(x => x.Results)
            .HasForeignKey(x => x.AccessReconciliationRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_AccessReconciliationRun");
        builder.HasOne(x => x.DetectedTechnicalAccess)
            .WithMany()
            .HasForeignKey(x => x.DetectedTechnicalAccessId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_DetectedTechnicalAccess");
        builder.HasOne(x => x.SecurityMatrixRow)
            .WithMany()
            .HasForeignKey(x => x.SecurityMatrixRowId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_SecurityMatrixRow");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_Person");
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_Account");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_TechnicalPlatform");
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_BusinessApplication");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_TechnicalRole");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessReconciliationResult_TechnicalPermission");
    }
}

