using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Certification;

public sealed class CertificationItemConfiguration : IEntityTypeConfiguration<CertificationItem>
{
    public void Configure(
        EntityTypeBuilder<CertificationItem> builder
    )
    {
        builder.HasIndex(x => new { x.CertificationCampaignRunId, x.SequenceNumber })
            .IsUnique();
        builder.HasIndex(x => new { x.CertificationCampaignRunId, x.CanonicalAccessKey })
            .IsUnique();
        builder.HasIndex(x => new { x.CertificationCampaignRunId, x.CertificationCampaignId });
        builder.HasIndex(x => x.CertificationCampaignId);
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder
            .HasIndex(x => new { x.PersonId, x.CertificationCampaignId })
            .HasDatabaseName("IX_CertificationItem_Person_Search")
            .IncludeProperties(x => new
            {
                x.IsDeleted,
                x.AccountId,
                x.TechnicalPlatformId,
                x.BusinessApplicationId,
                x.TechnicalRoleId,
                x.TechnicalPermissionId
            });
        builder.HasOne(x => x.CertificationCampaign)
            .WithMany()
            .HasForeignKey(x => x.CertificationCampaignId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItem_CertificationCampaign");
        builder.HasOne(x => x.CertificationCampaignRun)
            .WithMany(x => x.Items)
            .HasForeignKey(x => new { x.CertificationCampaignRunId, x.CertificationCampaignId })
            .HasPrincipalKey(x => new { x.Id, x.CertificationCampaignId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItem_CertificationCampaignRun");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItem_Person");
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItem_Account");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItem_TechnicalPlatform");
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItem_BusinessApplication");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItem_TechnicalRole");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItem_TechnicalPermission");
    }
}

