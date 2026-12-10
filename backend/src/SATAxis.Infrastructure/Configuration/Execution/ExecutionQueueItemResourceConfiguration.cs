using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ExecutionQueueItemResourceConfiguration : IEntityTypeConfiguration<ExecutionQueueItemResource>
{
    public void Configure(
        EntityTypeBuilder<ExecutionQueueItemResource> builder
    )
    {
        builder.ToTable("ExecutionQueueItemResource");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.Property(x => x.ResourceKey).HasMaxLength(512);
        builder.Property(x => x.AccessMode).HasMaxLength(32);
        builder.Property(x => x.SafeDescription).HasMaxLength(512);
        builder.HasIndex(x => x.ExecutionQueueItemId);
        builder.HasIndex(x => new { x.ExecutionQueueItemId, x.ResourceKey })
            .IsUnique();
        builder.HasIndex(x => new { x.ResourceKey, x.ResourceSequence })
            .HasFilter("[IsDeleted] = 0");
        builder.HasOne(x => x.ExecutionQueueItem)
            .WithMany(x => x.Resources)
            .HasForeignKey(x => x.ExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ExecutionQueueItemResource_ExecutionQueueItem_ExecutionQueueItemId");
    }
}
