using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Risk;

public sealed class SoDRuleConfiguration : IEntityTypeConfiguration<SoDRule>
{
    public void Configure(
        EntityTypeBuilder<SoDRule> builder
    )
    {
        builder.Property(x => x.IncompatibilityType).HasMaxLength(64);
        builder.Property(x => x.Severity).HasMaxLength(32);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDRule_TechnicalPlatform");
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDRule_BusinessApplication");
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasOne(x => x.FirstTechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.FirstTechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDRule_FirstTechnicalRole");
        builder.HasIndex(x => x.FirstTechnicalRoleId);
        builder.HasOne(x => x.SecondTechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.SecondTechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDRule_SecondTechnicalRole");
        builder.HasIndex(x => x.SecondTechnicalRoleId);
        builder.HasOne(x => x.FirstTechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.FirstTechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDRule_FirstTechnicalPermission");
        builder.HasIndex(x => x.FirstTechnicalPermissionId);
        builder.HasOne(x => x.SecondTechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.SecondTechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDRule_SecondTechnicalPermission");
        builder.HasIndex(x => x.SecondTechnicalPermissionId);
        builder.HasOne(x => x.SuggestedBySecurityMatrixVersion)
            .WithMany()
            .HasForeignKey(x => x.SuggestedBySecurityMatrixVersionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDRule_SuggestedBySecurityMatrixVersion");
        builder.HasIndex(x => x.SuggestedBySecurityMatrixVersionId);
    }
}

