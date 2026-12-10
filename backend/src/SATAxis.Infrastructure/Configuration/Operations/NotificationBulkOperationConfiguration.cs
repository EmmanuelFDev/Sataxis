using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class NotificationBulkOperationConfiguration : IEntityTypeConfiguration<NotificationBulkOperation>
{
    public void Configure(EntityTypeBuilder<NotificationBulkOperation> builder)
    {
        builder.Property(x => x.Action).HasMaxLength(32);
        builder.HasIndex(x => new { x.SysUserId, x.OperationId }).IsUnique();
    }
}
