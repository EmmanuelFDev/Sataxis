using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ExecutionQueueItemConfiguration : IEntityTypeConfiguration<ExecutionQueueItem>
{
    public void Configure(
        EntityTypeBuilder<ExecutionQueueItem> builder
    )
    {
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.Property(x => x.QueueName).HasMaxLength(128);
        builder.Property(x => x.JobType).HasMaxLength(128);
        builder.Property(x => x.OperationType).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Priority).HasMaxLength(64);
        builder.Property(x => x.RequestSource).HasMaxLength(64);
        builder.Property(x => x.EntityType).HasMaxLength(128);
        builder.Property(x => x.BaseSnapshotHash).HasMaxLength(64);
        builder.Property(x => x.CorrelationId).HasMaxLength(64);
        builder.Property(x => x.LockedByWorkerName).HasMaxLength(256);
        builder.Property(x => x.WaitingForResource).HasMaxLength(512);
        builder.Property(x => x.WaitingReasonCode).HasMaxLength(64);
        builder.HasIndex(x => x.RequestedBySysUserId).IsUnique(false);
        builder.HasIndex(x => x.PredecessorExecutionQueueItemId).IsUnique(false);
        builder.HasIndex(x => x.ParentExecutionQueueItemId).IsUnique(false);
        builder.HasIndex(x => x.WaitingForExecutionQueueItemId).IsUnique(false);
        // La reserva de una definición también consulta historia eliminada; necesita
        // un seek sin filtros que no reserve el rango de otros trabajos del Worker.
        builder.HasIndex(x => new { x.EntityType, x.EntityId, x.Status })
            .HasDatabaseName("IX_ExecutionQueueItem_EntityIdentity")
            .IncludeProperties(x => new { x.JobType, x.IsDeleted });
        builder.HasIndex(x => new { x.Status, x.AvailableAt, x.PriorityWeight }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.QueueName, x.Status, x.AvailableAt }).HasFilter("[IsDeleted] = 0")
            .IncludeProperties(x => new { x.LockedUntil, x.CancelRequested, x.PauseRequested, x.PriorityWeight, x.JobType });
        // Los sondeos de escenario no deben buscar JobType mediante miles de lookups
        // de tareas pendientes. Los recorridos temporales leen sólo su origen.
        builder.HasIndex(x => new { x.JobType, x.Status }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.RequestSource, x.EntityType, x.EntityId }).HasFilter("[IsDeleted] = 0")
            .IncludeProperties(x => new { x.Status, x.Attempts });
        builder.HasIndex(x => new { x.ParentExecutionQueueItemId, x.Status }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.LockedByWorkerName, x.LastHeartbeatAt }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.WaitingForExecutionQueueItemId, x.Status }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.EntityType, x.EntityId, x.OperationType, x.Status, x.EntitySequence }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.EntityType, x.EntityId, x.EntitySequence })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [EntityId] IS NOT NULL AND [EntitySequence] IS NOT NULL");
        builder.HasIndex(x => new { x.PredecessorExecutionQueueItemId, x.Status }).HasFilter("[IsDeleted] = 0");
        builder
            .HasIndex(x => new { x.AvailableAt, x.PriorityWeight, x.Id })
            .HasDatabaseName("IX_ExecutionQueueItem_Work")
            .HasFilter("[IsDeleted] = 0");
        builder.HasOne(x => x.RequestedBySysUser)
            .WithMany()
            .HasForeignKey(x => x.RequestedBySysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ExecutionQueueItem_RequestedBySysUser");
        builder.HasOne(x => x.PredecessorExecutionQueueItem)
            .WithMany()
            .HasForeignKey(x => x.PredecessorExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ExecutionQueueItem_Predecessor");
        builder.HasOne(x => x.ParentExecutionQueueItem)
            .WithMany()
            .HasForeignKey(x => x.ParentExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ExecutionQueueItem_Parent");
        builder.HasOne(x => x.WaitingForExecutionQueueItem)
            .WithMany()
            .HasForeignKey(x => x.WaitingForExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ExecutionQueueItem_WaitingFor");
    }
}

