using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class SecurityMatrixConfiguration : IEntityTypeConfiguration<SecurityMatrix>
{
    public void Configure(
        EntityTypeBuilder<SecurityMatrix> builder
    )
    {
        builder.Property(x => x.MatrixType).HasMaxLength(80);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.ToTable("SecurityMatrix", table => table.HasCheckConstraint(
            "CK_SecurityMatrix_Status",
            "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft',N'Loaded',N'PendingApproval',N'Approved',N'Published',N'Rejected',N'Obsolete')"));
        builder.HasAlternateKey(x => new { x.Id, x.MatrixGroupId })
            .HasName("AK_SecurityMatrix_Id_MatrixGroupId");
        builder.HasIndex(x => x.Code)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.MatrixGroupId);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasIndex(x => x.OrganizationUnitId);
        builder.HasIndex(x => x.OwnerPersonId);
        builder.HasIndex(x => new { x.CurrentVersionId, x.Id });
        builder.HasIndex(x => new { x.PublishedVersionId, x.Id });
        builder.Property(x => x.Status).HasMaxLength(32);
        builder.HasOne(x => x.MatrixGroup)
            .WithMany(x => x.SecurityMatrices)
            .HasForeignKey(x => x.MatrixGroupId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrix_MatrixGroup_MatrixGroupId");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrix_TechnicalPlatform_TechnicalPlatformId");
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrix_BusinessApplication_BusinessApplicationId");
        builder.HasOne(x => x.OrganizationUnit)
            .WithMany()
            .HasForeignKey(x => x.OrganizationUnitId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrix_OrganizationUnit_OrganizationUnitId");
        builder.HasOne(x => x.OwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.OwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrix_OwnerPerson");
        builder.HasOne(x => x.CurrentVersion)
            .WithMany()
            .HasForeignKey(x => new { x.CurrentVersionId, x.Id })
            .HasPrincipalKey(x => new { x.Id, x.SecurityMatrixId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrix_SecurityMatrixVersion_CurrentVersionId_Id");
        builder.HasOne(x => x.PublishedVersion)
            .WithMany()
            .HasForeignKey(x => new { x.PublishedVersionId, x.Id })
            .HasPrincipalKey(x => new { x.Id, x.SecurityMatrixId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrix_SecurityMatrixVersion_PublishedVersionId_Id");
        builder.Property(x => x.Id)
            .ValueGeneratedOnAdd()
            .UseIdentityColumn();
    }
}

