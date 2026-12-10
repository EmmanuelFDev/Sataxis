using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Certification;

public sealed class CertificationCampaignConfiguration : IEntityTypeConfiguration<CertificationCampaign>
{
    public void Configure(
        EntityTypeBuilder<CertificationCampaign> builder
    )
    {
        builder.Property(x => x.Type).HasMaxLength(64);
        builder.Property(x => x.LastExecutionStatus).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(256);
        builder.ToTable("CertificationCampaign", table => table.HasCheckConstraint(
            "CK_CertificationCampaign_Status",
            "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft',N'Scheduled',N'Running',N'Paused',N'PendingVerification',N'Completed',N'Cancelled',N'Failed')"));
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.Property(x => x.Status).HasMaxLength(32);
        builder.Property(x => x.VersionNumber).HasDefaultValue(1);
        builder.Property(x => x.CreationRequestId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.Schedule).HasMaxLength(128);
        builder.Property(x => x.RecurrenceFrequency).HasMaxLength(32);
        builder.Property(x => x.RecurrenceWeekDay).HasMaxLength(16);
        builder.Property(x => x.RecurrenceDayMode).HasMaxLength(16);
        builder.Property(x => x.RecurrenceWeekOrdinal).HasMaxLength(16);
        builder.Property(x => x.RecurrenceMonthInterval).HasDefaultValue(1);
        builder.Property(x => x.RecurrenceStatus).HasMaxLength(32);
        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasIndex(x => x.CreationRequestId).IsUnique();
        builder.HasIndex(x => x.CompanyId);
        builder.HasIndex(x => x.OwnerPersonId);
        builder.HasIndex(x => x.SourceCertificationCampaignId);
        builder.HasIndex(x => new { x.RecurrenceStatus, x.NextOccurrenceAt })
            .HasFilter("[IsDeleted] = 0 AND [RecurrenceStatus] = 'Active' AND [NextOccurrenceAt] IS NOT NULL");
        builder.HasOne(x => x.Company)
            .WithMany()
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationCampaign_Company");
        builder.HasOne(x => x.OwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.OwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationCampaign_OwnerPerson");
        builder.HasOne(x => x.SourceCampaign)
            .WithMany()
            .HasForeignKey(x => x.SourceCertificationCampaignId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationCampaign_SourceCampaign");
    }
}

