using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ActionGovernancePolicyConfiguration : IEntityTypeConfiguration<ActionGovernancePolicy>
{
    public void Configure(
        EntityTypeBuilder<ActionGovernancePolicy> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(128);
        builder.Property(x => x.Name).HasMaxLength(256);
        builder.Property(x => x.EntityType).HasMaxLength(128);
        builder.Property(x => x.OperationType).HasMaxLength(64);
        builder.Property(x => x.ExecutionMode).HasMaxLength(32);
        builder.Property(x => x.OperationReasonMode).HasMaxLength(16);
        builder.Property(x => x.Status).HasMaxLength(32);
        ApprovalLevelsConfiguration.ConfigureFlows(builder.Property(x => x.Flows));
        builder.ToTable("ActionGovernancePolicy", "sataxis", table =>
        {
            table.HasCheckConstraint(
                "CK_ActionGovernancePolicy_RequiredApprovalCount",
                $"[RequiredApprovalCount] >= 0 AND [RequiredApprovalCount] <= {ApprovalWorkflowRules.MaximumLevels}");
            table.HasCheckConstraint(
                "CK_ActionGovernancePolicy_ExecutionMode",
                "[ExecutionMode] IN ('Immediate', 'Governed')");
            table.HasCheckConstraint(
                "CK_ActionGovernancePolicy_OperationReasonMode",
                "[OperationReasonMode] IN ('Inherit', 'Hidden', 'Optional', 'Required')");
            table.HasCheckConstraint(
                "CK_ActionGovernancePolicy_ImmediateApprovalCount",
                "[ExecutionMode] = 'Governed' OR [RequiredApprovalCount] = 0");
            table.HasCheckConstraint(
                "CK_ActionGovernancePolicy_Status",
                "[Status] IN ('Active', 'Inactive')");
        });
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasMany(x => x.Operations).WithOne(x => x.Policy).HasForeignKey(x => x.PolicyId)
            .OnDelete(DeleteBehavior.ClientNoAction);
        builder.Navigation(x => x.Operations).AutoInclude();
    }
}
