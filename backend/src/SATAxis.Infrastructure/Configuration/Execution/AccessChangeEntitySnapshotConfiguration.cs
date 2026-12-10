using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class AccessChangeEntitySnapshotConfiguration : IEntityTypeConfiguration<AccessChangeEntitySnapshot>
{
    public void Configure(
        EntityTypeBuilder<AccessChangeEntitySnapshot> builder
    )
    {
        builder.ToTable("AccessChangeEntitySnapshot");
        builder.HasKey(x => x.Id).HasName("PK_AccessChangeEntitySnapshot");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.EntityType).HasMaxLength(64);
        builder.Property(x => x.BeforeJson).HasColumnType("nvarchar(max)").HasDefaultValue("{}");
        builder.Property(x => x.AfterJson).HasColumnType("nvarchar(max)").HasDefaultValue("{}");
        builder.Property(x => x.ReversalJson).HasColumnType("nvarchar(max)").HasDefaultValue("{}");
        builder.Property(x => x.BaseSnapshotHash).HasMaxLength(64).HasDefaultValue(string.Empty);
        builder.Property(x => x.EffectiveSnapshotHash).HasMaxLength(64).HasDefaultValue(string.Empty);
        builder.Property(x => x.ApplicationCheckpointJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue(AccessChangeSnapshotStatuses.PendingApproval);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasQueryFilter(x => !x.IsDeleted);
        builder.HasIndex(x => x.RebasedFromExecutionQueueItemId);
        builder.HasIndex(x => x.ExecutionQueueItemId)
            .IsUnique()
            .HasDatabaseName("UX_AccessChangeEntitySnapshot_ExecutionQueueItem");
        builder.HasOne(x => x.ExecutionQueueItem)
            .WithOne(x => x.AccessChangeEntitySnapshot)
            .HasForeignKey<AccessChangeEntitySnapshot>(x => x.ExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessChangeEntitySnapshot_ExecutionQueueItem");
        builder.HasOne(x => x.RebasedFromExecutionQueueItem)
            .WithMany()
            .HasForeignKey(x => x.RebasedFromExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessChangeEntitySnapshot_RebasedFromExecutionQueueItem");
    }
}

