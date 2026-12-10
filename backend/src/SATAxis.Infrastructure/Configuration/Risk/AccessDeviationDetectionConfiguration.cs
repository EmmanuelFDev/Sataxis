using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Risk;

public sealed class AccessDeviationDetectionConfiguration : IEntityTypeConfiguration<AccessDeviationDetection>
{
    public void Configure(EntityTypeBuilder<AccessDeviationDetection> builder)
    {
        builder.Property(x => x.OriginKey).HasMaxLength(64);
        builder.HasIndex(x => x.OriginKey).IsUnique();
        builder.HasIndex(x => new { x.AccessDeviationCaseId, x.DetectedAt });
        builder.HasOne(x => x.Case).WithMany(x => x.Detections)
            .HasForeignKey(x => x.AccessDeviationCaseId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Deviation).WithMany(x => x.Detections)
            .HasForeignKey(x => x.AccessDeviationId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<CertificationCampaignRun>().WithMany()
            .HasForeignKey(x => x.CertificationCampaignRunId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AccessReconciliationRun>().WithMany()
            .HasForeignKey(x => x.AccessReconciliationRunId).OnDelete(DeleteBehavior.NoAction);
    }
}
