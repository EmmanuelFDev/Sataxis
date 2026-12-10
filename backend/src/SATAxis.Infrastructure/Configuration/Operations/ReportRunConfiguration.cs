using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class ReportRunConfiguration : IEntityTypeConfiguration<ReportRun>
{
    public void Configure(
        EntityTypeBuilder<ReportRun> builder
    )
    {
        builder.Property(x => x.ReportCode).HasMaxLength(450);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.ContentType).HasMaxLength(256);
        builder.HasIndex(x => x.RunNumber).IsUnique();
        builder.Property(x => x.ExportPurpose).HasMaxLength(32);
        builder.HasIndex(x => x.ExportRequestId).IsUnique().HasFilter("[ExportRequestId] IS NOT NULL");
        builder.HasIndex(x => x.CertificationRunPublicId);
        builder.HasIndex(x => x.ReportDefinitionId);
        builder.HasOne(x => x.ReportDefinition)
            .WithMany()
            .HasForeignKey(x => x.ReportDefinitionId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

