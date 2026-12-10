using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Certification;

public sealed class CertificationCampaignRunConfiguration : IEntityTypeConfiguration<CertificationCampaignRun>
{
    public void Configure(
        EntityTypeBuilder<CertificationCampaignRun> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.EvidenceStatus).HasMaxLength(32);
        builder.Property(x => x.RecurrenceCronExpressionSnapshot).HasMaxLength(128);
        builder.Property(x => x.SystemTimeZoneIdSnapshot).HasMaxLength(128);
        builder.Property(x => x.VerificationComment).HasMaxLength(2000);
        builder.HasAlternateKey(x => new { x.Id, x.CertificationCampaignId })
            .HasName("AK_CertificationCampaignRun_Id_CertificationCampaignId");
        builder.HasIndex(x => x.RunNumber).IsUnique();
        builder.HasIndex(x => new { x.CertificationCampaignId, x.StartedAt });
        builder.HasIndex(x => new { x.CertificationCampaignId, x.RecurrenceRevision, x.ScheduledOccurrenceAt })
            .IsUnique()
            .HasFilter("[RecurrenceRevision] IS NOT NULL AND [ScheduledOccurrenceAt] IS NOT NULL");
        builder.HasIndex(x => x.RetryOfCertificationCampaignRunId);
        builder.HasIndex(x => x.VerifiedBySysUserId);
        builder.HasOne<SysUser>().WithMany().HasForeignKey(x => x.RequestedBySysUserIdSnapshot)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.CertificationCampaign)
            .WithMany(x => x.Runs)
            .HasForeignKey(x => x.CertificationCampaignId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationCampaignRun_CertificationCampaign");
        builder.HasOne(x => x.RetryOfCertificationCampaignRun)
            .WithMany()
            .HasForeignKey(x => x.RetryOfCertificationCampaignRunId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.VerifiedBySysUser)
            .WithMany()
            .HasForeignKey(x => x.VerifiedBySysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationCampaignRun_VerifiedBySysUser");
    }
}

