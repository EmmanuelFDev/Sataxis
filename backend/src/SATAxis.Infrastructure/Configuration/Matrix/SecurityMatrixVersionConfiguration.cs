using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class SecurityMatrixVersionConfiguration : IEntityTypeConfiguration<SecurityMatrixVersion>
{
    public void Configure(
        EntityTypeBuilder<SecurityMatrixVersion> builder
    )
    {
        builder.ToTable("SecurityMatrixVersion", table => table.HasCheckConstraint(
            "CK_SecurityMatrixVersion_Status",
            "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft',N'Loaded',N'PendingApproval',N'Approved',N'Published',N'Rejected',N'Archived')"));
        builder.HasAlternateKey(x => new { x.Id, x.SecurityMatrixId })
            .HasName("AK_SecurityMatrixVersion_Id_SecurityMatrixId");
        builder.HasIndex(x => new { x.SecurityMatrixId, x.VersionNumber })
            .IsUnique();
        builder.HasIndex(x => new { x.CreatedFromVersionId, x.SecurityMatrixId });
        builder.Property(x => x.Status).HasMaxLength(32);
        builder.Property(x => x.DefinitionJson).HasDefaultValue("");

        builder.HasOne(x => x.SecurityMatrix)
            .WithMany(x => x.Versions)
            .HasForeignKey(x => x.SecurityMatrixId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixVersion_SecurityMatrix_SecurityMatrixId");
        builder.HasOne(x => x.CreatedFromVersion)
            .WithMany(x => x.DerivedVersions)
            .HasForeignKey(x => new { x.CreatedFromVersionId, x.SecurityMatrixId })
            .HasPrincipalKey(x => new { x.Id, x.SecurityMatrixId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixVersion_SecurityMatrixVersion_CreatedFromVersionId_SecurityMatrixId");
        builder.HasOne(x => x.SubmittedBySysUser)
            .WithMany()
            .HasForeignKey(x => x.SubmittedBySysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixVersion_SubmittedBySysUser");
        builder.HasOne(x => x.ApprovedBySysUser)
            .WithMany()
            .HasForeignKey(x => x.ApprovedBySysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixVersion_ApprovedBySysUser");
        builder.HasOne(x => x.PublishedBySysUser)
            .WithMany()
            .HasForeignKey(x => x.PublishedBySysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SecurityMatrixVersion_PublishedBySysUser");
    }
}

