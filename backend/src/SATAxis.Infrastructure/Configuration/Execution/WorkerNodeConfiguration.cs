using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class WorkerNodeConfiguration : IEntityTypeConfiguration<WorkerNode>
{
    public void Configure(
        EntityTypeBuilder<WorkerNode> builder
    )
    {
        builder.Property(x => x.WorkerName).HasMaxLength(256);
        builder.Property(x => x.MachineName).HasMaxLength(256);
        builder.Property(x => x.ServiceVersion).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasIndex(x => x.WorkerName).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.Status, x.LastHeartbeatAt }).HasFilter("[IsDeleted] = 0");
    }
}

