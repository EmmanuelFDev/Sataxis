using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Risk;

public sealed class AccessPolicyExceptionConfiguration : IEntityTypeConfiguration<AccessPolicyException>
{
    public void Configure(
        EntityTypeBuilder<AccessPolicyException> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(32);
        builder.Property(x => x.Justification).HasMaxLength(4000);
        builder.HasIndex(x => x.CertificationCampaignId);
        builder.HasIndex(x => x.CertificationItemId);
        builder.HasIndex(x => x.AccessDeviationId);
        builder.HasIndex(x => new { x.Status, x.ExpiresAt })
            .HasFilter("[IsDeleted] = 0");
        builder.HasOne(x => x.ApprovedBySysUser)
            .WithMany()
            .HasForeignKey(x => x.ApprovedBySysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessPolicyException_ApprovedBySysUser");
        builder.HasOne(x => x.CertificationCampaign)
            .WithMany()
            .HasForeignKey(x => x.CertificationCampaignId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessPolicyException_CertificationCampaign");
        builder.HasOne(x => x.CertificationItem)
            .WithMany()
            .HasForeignKey(x => x.CertificationItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessPolicyException_CertificationItem");
        builder.HasOne(x => x.AccessDeviation)
            .WithMany(x => x.PolicyExceptions)
            .HasForeignKey(x => x.AccessDeviationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessPolicyException_AccessDeviation");
    }
}

