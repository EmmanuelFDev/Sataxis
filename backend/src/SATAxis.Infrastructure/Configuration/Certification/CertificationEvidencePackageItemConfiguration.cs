using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Certification;

public sealed class CertificationEvidencePackageItemConfiguration : IEntityTypeConfiguration<CertificationEvidencePackageItem>
{
    public void Configure(
        EntityTypeBuilder<CertificationEvidencePackageItem> builder
    )
    {
        builder.Property(x => x.EvidenceType).HasMaxLength(128);
        builder.HasIndex(x => x.CertificationEvidencePackageId);
        builder.HasOne(x => x.CertificationEvidencePackage)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.CertificationEvidencePackageId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationEvidencePackageItem_CertificationEvidencePackage");
    }
}

