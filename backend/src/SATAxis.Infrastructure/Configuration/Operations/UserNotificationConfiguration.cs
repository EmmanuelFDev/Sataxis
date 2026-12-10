using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class UserNotificationConfiguration : IEntityTypeConfiguration<UserNotification>
{
    public void Configure(EntityTypeBuilder<UserNotification> builder)
    {
        builder.Property(x => x.ReceiptReason).HasMaxLength(UserNotification.ReceiptReasonMaximumLength);
        builder.HasIndex(x => new { x.NotificationOccurrenceId, x.RecipientSysUserId }).IsUnique();
        builder.HasIndex(x => new { x.RecipientSysUserId, x.IsArchived, x.CreatedAt, x.Id });
        builder.HasOne(x => x.Occurrence).WithMany().HasForeignKey(x => x.NotificationOccurrenceId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SysUser>().WithMany().HasForeignKey(x => x.RecipientSysUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
