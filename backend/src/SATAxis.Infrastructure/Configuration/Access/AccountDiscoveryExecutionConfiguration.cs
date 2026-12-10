using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccountDiscoveryExecutionConfiguration : IEntityTypeConfiguration<AccountDiscoveryExecution>
{
    public void Configure(EntityTypeBuilder<AccountDiscoveryExecution> builder)
    {
        builder.Property(x => x.SourceRevision).HasMaxLength(64);
        builder.Property(x => x.ExternalScope).HasMaxLength(256);
        builder.Property(x => x.ExternalAccountIdType).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasIndex(x => new { x.CertificationCampaignRunId, x.ConnectorId }).IsUnique();
        builder.HasOne(x => x.CertificationCampaignRun).WithMany().HasForeignKey(x => x.CertificationCampaignRunId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Connector).WithMany().HasForeignKey(x => x.ConnectorId).OnDelete(DeleteBehavior.NoAction);
    }
}
