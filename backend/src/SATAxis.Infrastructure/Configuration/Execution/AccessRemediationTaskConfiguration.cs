using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class AccessRemediationTaskConfiguration : IEntityTypeConfiguration<AccessRemediationTask>
{
    public void Configure(
        EntityTypeBuilder<AccessRemediationTask> builder
    )
    {
        builder.HasIndex(x => x.TaskNumber).IsUnique();
        builder.HasIndex(x => x.AccessDeviationId);
        builder.HasIndex(x => x.CertificationCampaignId);
        builder.HasIndex(x => x.CertificationItemId);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasIndex(x => x.PersonId);
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.ApplicationConnectorAccountRecipientId);
        builder.HasIndex(x => x.ConnectorId);
        builder.HasIndex(x => x.AccountTechnicalConnectionId);
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder.HasIndex(x => x.ResponsibleSysUserId);
        builder.HasIndex(x => x.VerifierSysUserId);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.EffectiveGovernancePolicyName).HasMaxLength(256);
        builder.Property(x => x.GovernancePolicyIds).HasMaxLength(2000);
        builder.Property(x => x.Justification).HasMaxLength(4000);
        builder.Property(x => x.OperationReasonContextJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.EffectiveOperationHash).HasMaxLength(64);
        builder.Property(x => x.AssignmentSourcesSnapshotJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.RemediationType).HasMaxLength(64);
        builder.Property<string>("ActivePermissionOperationKey")
            .HasMaxLength(256)
            .HasComputedColumnSql("CAST(CASE WHEN [IsDeleted] = 0 AND [AccountId] IS NOT NULL AND [ConnectorId] IS NOT NULL AND [TechnicalPermissionId] IS NOT NULL AND [Status] IN ('Created', 'PendingApproval', 'Approved', 'PendingExecution', 'Running', 'VerificationPending') THEN CONCAT(CONVERT(varchar(20), [AccountId]), ':', COALESCE(CONVERT(varchar(20), [ApplicationConnectorAccountRecipientId]), '0'), ':', CONVERT(varchar(20), [ConnectorId]), ':', CONVERT(varchar(20), [TechnicalPermissionId]), ':', [RemediationType]) ELSE NULL END AS nvarchar(256))", stored: true);
        builder.Property<string>("ActiveRoleOperationKey")
            .HasMaxLength(256)
            .HasComputedColumnSql("CAST(CASE WHEN [IsDeleted] = 0 AND [AccountId] IS NOT NULL AND [ConnectorId] IS NOT NULL AND [TechnicalRoleId] IS NOT NULL AND [Status] IN ('Created', 'PendingApproval', 'Approved', 'PendingExecution', 'Running', 'VerificationPending') THEN CONCAT(CONVERT(varchar(20), [AccountId]), ':', COALESCE(CONVERT(varchar(20), [ApplicationConnectorAccountRecipientId]), '0'), ':', CONVERT(varchar(20), [ConnectorId]), ':', CONVERT(varchar(20), [TechnicalRoleId]), ':', [RemediationType]) ELSE NULL END AS nvarchar(256))", stored: true);
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_AccessRemediationTask_RequiredApprovalCount", "[RequiredApprovalCount] >= 0");
            table.HasCheckConstraint("CK_AccessRemediationTask_ApprovalCount", "[ApprovalCount] >= 0");
            table.HasCheckConstraint("CK_AccessRemediationTask_SingleTechnicalTarget", "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL");
        });
        builder.HasIndex(x => new { x.ApplicationConnectorAccountRecipientId, x.TechnicalPermissionId, x.Status })
            .HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.ApplicationConnectorAccountRecipientId, x.TechnicalRoleId, x.Status })
            .HasFilter("[IsDeleted] = 0");
        builder.HasIndex("ActivePermissionOperationKey")
            .IsUnique()
            .HasDatabaseName("UX_AccessRemediationTask_ActivePermissionOperation")
            .HasFilter("[IsDeleted] = 0 AND [AccountId] IS NOT NULL AND [ConnectorId] IS NOT NULL AND [TechnicalPermissionId] IS NOT NULL AND [Status] IN ('Created', 'PendingApproval', 'Approved', 'PendingExecution', 'Running', 'VerificationPending')");
        builder.HasIndex("ActiveRoleOperationKey")
            .IsUnique()
            .HasDatabaseName("UX_AccessRemediationTask_ActiveRoleOperation")
            .HasFilter("[IsDeleted] = 0 AND [AccountId] IS NOT NULL AND [ConnectorId] IS NOT NULL AND [TechnicalRoleId] IS NOT NULL AND [Status] IN ('Created', 'PendingApproval', 'Approved', 'PendingExecution', 'Running', 'VerificationPending')");
        builder.HasOne(x => x.AccessDeviation)
            .WithMany(x => x.RemediationTasks)
            .HasForeignKey(x => x.AccessDeviationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_AccessDeviation");
        builder.HasOne(x => x.CertificationCampaign)
            .WithMany()
            .HasForeignKey(x => x.CertificationCampaignId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_CertificationCampaign");
        builder.HasOne(x => x.CertificationItem)
            .WithMany()
            .HasForeignKey(x => x.CertificationItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_CertificationItem");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_TechnicalPlatform");
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_BusinessApplication");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_Person");
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_Account");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_TechnicalRole");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_TechnicalPermission");
        builder.HasOne(x => x.ApplicationConnectorAccountRecipient)
            .WithMany()
            .HasForeignKey(x => x.ApplicationConnectorAccountRecipientId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_ApplicationConnectorAccountRecipient");
        builder.HasOne(x => x.Connector)
            .WithMany()
            .HasForeignKey(x => x.ConnectorId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_Connector");
        builder.HasOne(x => x.AccountTechnicalConnection)
            .WithMany()
            .HasForeignKey(x => x.AccountTechnicalConnectionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_AccountTechnicalConnection");
        builder.HasOne(x => x.ResponsibleSysUser)
            .WithMany()
            .HasForeignKey(x => x.ResponsibleSysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_ResponsibleSysUser");
        builder.HasOne(x => x.VerifierSysUser)
            .WithMany()
            .HasForeignKey(x => x.VerifierSysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationTask_VerifierSysUser");
    }
}

