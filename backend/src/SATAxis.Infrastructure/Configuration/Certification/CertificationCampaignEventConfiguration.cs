using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Certification;

public sealed class CertificationCampaignEventConfiguration : IEntityTypeConfiguration<CertificationCampaignEvent>
{
    public void Configure(
        EntityTypeBuilder<CertificationCampaignEvent> builder
    )
    {
        builder.HasIndex(x => new { x.CertificationCampaignId, x.CertificationCampaignRunId, x.OccurredAt });
        builder.HasIndex(x => new { x.CertificationCampaignRunId, x.CertificationCampaignId });
        builder.HasOne(x => x.CertificationCampaign)
            .WithMany(x => x.Events)
            .HasForeignKey(x => x.CertificationCampaignId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationCampaignEvent_CertificationCampaign");
        builder.HasOne(x => x.CertificationCampaignRun)
            .WithMany(x => x.Events)
            .HasForeignKey(x => new { x.CertificationCampaignRunId, x.CertificationCampaignId })
            .HasPrincipalKey(x => new { x.Id, x.CertificationCampaignId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationCampaignEvent_CertificationCampaignRun");
    }
}

