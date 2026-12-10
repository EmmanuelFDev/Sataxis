using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Risk;

public sealed class AccessDeviationConfiguration : IEntityTypeConfiguration<AccessDeviation>
{
    public void Configure(
        EntityTypeBuilder<AccessDeviation> builder
    )
    {
        builder.HasOne(x => x.TrackingCase).WithMany(x => x.Deviations)
            .HasForeignKey(x => x.AccessDeviationCaseId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Connector>().WithMany().HasForeignKey(x => x.ConnectorId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => x.DeviationNumber).IsUnique();
        builder.HasIndex(x => x.AccessReconciliationRunId);
        builder.HasIndex(x => x.CertificationCampaignId);
        builder.HasIndex(x => x.CertificationItemId)
            .IsUnique()
            .HasFilter("[CertificationItemId] IS NOT NULL");
        builder.HasIndex(x => x.PersonId);
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder.HasIndex(x => new { x.Status, x.DeviationType, x.Severity });
        builder.HasIndex(x => new { x.PersonId, x.BusinessApplicationConnectorId, x.DeviationType, x.Status })
            .HasFilter("[IsDeleted] = 0 AND [BusinessApplicationConnectorId] IS NOT NULL");
        builder.HasOne(x => x.BusinessApplicationConnector)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationConnectorId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_BusinessApplicationConnector");
        builder.HasOne(x => x.AssignedSysUser)
            .WithMany()
            .HasForeignKey(x => x.AssignedSysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_AssignedSysUser");
        builder.HasOne(x => x.AccessReconciliationRun)
            .WithMany(x => x.AccessDeviations)
            .HasForeignKey(x => x.AccessReconciliationRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_AccessReconciliationRun");
        builder.HasOne(x => x.CertificationCampaign)
            .WithMany()
            .HasForeignKey(x => x.CertificationCampaignId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_CertificationCampaign");
        builder.HasOne(x => x.CertificationItem)
            .WithOne(x => x.AccessDeviation)
            .HasForeignKey<AccessDeviation>(x => x.CertificationItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_CertificationItem");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_Person");
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_Account");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_TechnicalPlatform");
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_BusinessApplication");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_TechnicalRole");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessDeviation_TechnicalPermission");
    }
}

