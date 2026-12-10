using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class SecurityMatrixRowConfiguration : IEntityTypeConfiguration<SecurityMatrixRow>
{
    public void Configure(
        EntityTypeBuilder<SecurityMatrixRow> builder
    )
    {
        builder.Property(x => x.ExpectedAccessType).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_SecurityMatrixRow_SingleTechnicalTarget",
            "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL"));
        builder.HasIndex(x => new { x.SecurityMatrixVersionId, x.RowNumber })
            .IsUnique();
        builder.HasIndex(x => x.PersonId);
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasIndex(x => x.OrganizationUnitId);
        builder.HasIndex(x => x.PositionId);
        builder.HasIndex(x => x.TechnicalAccessResourceId);
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder.HasOne(x => x.SecurityMatrixVersion)
            .WithMany(x => x.Rows)
            .HasForeignKey(x => x.SecurityMatrixVersionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_SecurityMatrixVersion_SecurityMatrixVersionId");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_Person_PersonId");
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_Account_AccountId");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_TechnicalPlatform_TechnicalPlatformId");
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_BusinessApplication_BusinessApplicationId");
        builder.HasOne(x => x.OrganizationUnit)
            .WithMany()
            .HasForeignKey(x => x.OrganizationUnitId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_OrganizationUnit_OrganizationUnitId");
        builder.HasOne(x => x.Position)
            .WithMany()
            .HasForeignKey(x => x.PositionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_Position_PositionId");
        builder.HasOne(x => x.TechnicalAccessResource)
            .WithMany()
            .HasForeignKey(x => x.TechnicalAccessResourceId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_TechnicalAccessResource_TechnicalAccessResourceId");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_TechnicalRole_TechnicalRoleId");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixRow_TechnicalPermission_TechnicalPermissionId");
    }
}

