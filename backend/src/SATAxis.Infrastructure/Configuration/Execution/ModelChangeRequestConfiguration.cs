using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ModelChangeRequestConfiguration : IEntityTypeConfiguration<ModelChangeRequest>
{
    public void Configure(EntityTypeBuilder<ModelChangeRequest> builder)
    {
        builder.ToTable("ModelChangeRequest", table =>
        {
            table.HasCheckConstraint("CK_ModelChangeRequest_Application",
                "([Status] = 'Applied' AND [AppliedAt] IS NOT NULL) OR ([Status] <> 'Applied' AND [AppliedAt] IS NULL)");
            table.HasCheckConstraint("CK_ModelChangeRequest_Schedule",
                "([ScheduledAt] IS NULL AND [ExecutionQueueItemId] IS NULL AND [Status] <> 'Scheduled') OR " +
                "([ScheduledAt] IS NOT NULL AND [ExecutionQueueItemId] IS NOT NULL)");
            table.HasCheckConstraint("CK_ModelChangeRequest_Approval",
                "[Status] NOT IN ('Accepted','Applied','Scheduled','Failed') OR [ApprovalStatus] IN ('Approved','NotRequired')");
            table.HasCheckConstraint("CK_ModelChangeRequest_Intent",
                "[EntityId] > 0 AND [SubmissionKey] <> '00000000-0000-0000-0000-000000000000' AND LEN([IntentHash]) = 64");
        });
        builder.Property(x => x.EntityType).HasMaxLength(128);
        builder.Property(x => x.OperationType).HasMaxLength(64);
        builder.Property(x => x.RequestSource).HasMaxLength(64);
        builder.Property(x => x.CorrelationId).HasMaxLength(64);
        builder.Property(x => x.IntentHash).HasMaxLength(64);
        builder.Property(x => x.ApprovalStatus).HasMaxLength(32);
        builder.Property(x => x.Status).HasMaxLength(32);
        builder.HasIndex(x => new { x.RequestedBySysUserId, x.SubmissionKey }).IsUnique();
        builder.HasIndex(x => new { x.EntityType, x.EntityId, x.Status });
        builder.HasIndex(x => new { x.Status, x.CreatedAt, x.Id });
        builder.HasOne<SysUser>().WithMany().HasForeignKey(x => x.RequestedBySysUserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ExecutionQueueItem>().WithOne().HasForeignKey<ModelChangeRequest>(x => x.ExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => x.ExecutionQueueItemId).IsUnique().HasFilter("[ExecutionQueueItemId] IS NOT NULL");
    }
}
