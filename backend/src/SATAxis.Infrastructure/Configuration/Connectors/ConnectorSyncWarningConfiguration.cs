using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class ConnectorSyncWarningConfiguration : IEntityTypeConfiguration<ConnectorSyncWarning>
{
    public void Configure(
        EntityTypeBuilder<ConnectorSyncWarning> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(128);
        builder.HasIndex(x => x.ConnectorRunId);
        builder.HasOne(x => x.ConnectorRun)
            .WithMany(x => x.SyncWarnings)
            .HasForeignKey(x => x.ConnectorRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ConnectorSyncWarning_ConnectorRun");
    }
}

