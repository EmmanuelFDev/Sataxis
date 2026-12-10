using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Certification;

public sealed class CertificationEvidencePackageConfiguration : IEntityTypeConfiguration<CertificationEvidencePackage>
{
    public void Configure(
        EntityTypeBuilder<CertificationEvidencePackage> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(320);
        builder.HasIndex(x => x.PackageNumber).IsUnique();
        builder.HasOne(x => x.CertificationCampaignRun)
            .WithMany(x => x.EvidencePackages)
            .HasForeignKey(x => x.CertificationCampaignRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationEvidencePackage_CertificationCampaignRun");
    }
}

