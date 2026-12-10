using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ExecutionQueueItemLogConfiguration : IEntityTypeConfiguration<ExecutionQueueItemLog>
{
    public void Configure(
        EntityTypeBuilder<ExecutionQueueItemLog> builder
    )
    {
        builder.Property(x => x.Level).HasMaxLength(64);
        builder.HasIndex(x => x.ExecutionQueueItemId);
        builder.HasIndex(x => new { x.ExecutionQueueItemId, x.Timestamp }).HasFilter("[IsDeleted] = 0");
        builder.HasOne(x => x.ExecutionQueueItem)
            .WithMany(x => x.Logs)
            .HasForeignKey(x => x.ExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ExecutionQueueItemLog_ExecutionQueueItem");
    }
}

