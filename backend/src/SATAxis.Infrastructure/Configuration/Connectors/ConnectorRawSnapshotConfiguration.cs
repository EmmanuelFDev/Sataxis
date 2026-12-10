using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class ConnectorRawSnapshotConfiguration : IEntityTypeConfiguration<ConnectorRawSnapshot>
{
    public void Configure(
        EntityTypeBuilder<ConnectorRawSnapshot> builder
    )
    {
        builder.Property(x => x.SourceType).HasMaxLength(128);
        builder.HasIndex(x => x.ConnectorRunId);
        builder.HasOne(x => x.ConnectorRun)
            .WithMany(x => x.RawSnapshots)
            .HasForeignKey(x => x.ConnectorRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ConnectorRawSnapshot_ConnectorRun");
    }
}

