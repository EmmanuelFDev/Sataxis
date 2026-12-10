using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class ConnectorSyncErrorConfiguration : IEntityTypeConfiguration<ConnectorSyncError>
{
    public void Configure(
        EntityTypeBuilder<ConnectorSyncError> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(128);
        builder.HasIndex(x => x.ConnectorRunId);
        builder.HasOne(x => x.ConnectorRun)
            .WithMany(x => x.SyncErrors)
            .HasForeignKey(x => x.ConnectorRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ConnectorSyncError_ConnectorRun");
    }
}

