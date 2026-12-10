using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class ConnectorRunLogConfiguration : IEntityTypeConfiguration<ConnectorRunLog>
{
    public void Configure(
        EntityTypeBuilder<ConnectorRunLog> builder
    )
    {
        builder.HasIndex(x => new { x.ConnectorRunId, x.IsDeleted, x.Timestamp })
            .IncludeProperties(x => x.Level);
        builder.HasOne(x => x.ConnectorRun)
            .WithMany(x => x.Logs)
            .HasForeignKey(x => x.ConnectorRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ConnectorRunLog_ConnectorRun");
    }
}

