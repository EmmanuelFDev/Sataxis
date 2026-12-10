using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(
        EntityTypeBuilder<Notification> builder
    )
    {
        builder.Property(x => x.SourceEntityType).HasMaxLength(128);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasIndex(x => x.RecipientSysUserId);
        builder.Property(x => x.DeliveryKey).HasMaxLength(64);
        builder.HasIndex(x => x.DeliveryKey).IsUnique().HasFilter("[DeliveryKey] IS NOT NULL");
        builder.Property(x => x.EmailType).HasMaxLength(64);
        builder.Property(x => x.EmailScopeKey).HasMaxLength(256);
        builder.Property(x => x.RecipientKey).HasMaxLength(64);
        builder.Property(x => x.RecipientEmail).HasMaxLength(320);
        builder.Property(x => x.LastAttemptOutcome).HasMaxLength(32);
        builder.Property(x => x.LastDeliveryErrorCode).HasMaxLength(64);
        builder.HasIndex(x => new { x.EmailScopeKey, x.EmailType });
        builder.HasIndex(x => x.ExecutionQueueItemId).IsUnique().HasFilter("[ExecutionQueueItemId] IS NOT NULL");
        builder.HasOne(x => x.ExecutionQueueItem).WithMany().HasForeignKey(x => x.ExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Person>().WithMany().HasForeignKey(x => x.RecipientPersonId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.RecipientSysUser)
            .WithMany()
            .HasForeignKey(x => x.RecipientSysUserId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

