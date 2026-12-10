using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccessGovernancePolicyConfiguration : IEntityTypeConfiguration<AccessGovernancePolicy>
{
    public void Configure(
        EntityTypeBuilder<AccessGovernancePolicy> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(128);
        builder.Property(x => x.Name).HasMaxLength(256);
        builder.Property(x => x.MinimumCriticality).HasMaxLength(32);
        builder.Property(x => x.ConnectorType).HasMaxLength(64);
        builder.Property(x => x.TechnicalAction).HasMaxLength(128);
        builder.Property(x => x.Status).HasMaxLength(64);
        SATAxis.Infrastructure.Configuration.Execution.ApprovalLevelsConfiguration.ConfigureFlows(builder.Property(x => x.Flows));
        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_AccessGovernancePolicy_RequiredApprovalCount",
                $"[RequiredApprovalCount] >= 0 AND [RequiredApprovalCount] <= {ApprovalWorkflowRules.MaximumLevels}");
            table.HasCheckConstraint("CK_AccessGovernancePolicy_SingleTechnicalTarget", "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL");
        });
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasIndex(x => x.ConnectorId);
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder.HasOne(x => x.TechnicalPlatform).WithMany().HasForeignKey(x => x.TechnicalPlatformId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.BusinessApplication).WithMany().HasForeignKey(x => x.BusinessApplicationId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Connector).WithMany().HasForeignKey(x => x.ConnectorId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.TechnicalRole).WithMany().HasForeignKey(x => x.TechnicalRoleId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.TechnicalPermission).WithMany().HasForeignKey(x => x.TechnicalPermissionId).OnDelete(DeleteBehavior.NoAction);
    }
}
