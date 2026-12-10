using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class NotificationOccurrenceConfiguration : IEntityTypeConfiguration<NotificationOccurrence>
{
    public void Configure(EntityTypeBuilder<NotificationOccurrence> builder)
    {
        builder.Property(x => x.EventKey).HasMaxLength(400);
        builder.HasIndex(x => x.EventKey).IsUnique();
        builder.Property(x => x.Kind).HasMaxLength(64);
        builder.Property(x => x.Title).HasMaxLength(512);
        builder.Property(x => x.Summary).HasMaxLength(4000);
        builder.Property(x => x.Severity).HasMaxLength(32);
        builder.Property(x => x.SourceType).HasMaxLength(64);
        builder.Property(x => x.ResourceType).HasMaxLength(128);
        builder.Property(x => x.PermissionModule).HasMaxLength(128);
        builder.Property(x => x.PermissionAction).HasMaxLength(64);
        builder.Property(x => x.Reference).HasMaxLength(512);
        builder.Property(x => x.AccessCycleKey).HasMaxLength(64);
        builder.Property(x => x.ContextJson).HasColumnType("nvarchar(max)");
        builder.HasIndex(x => x.ExecutionId);
        builder.HasIndex(x => new { x.SourceId, x.AccessCycleKey });
    }
}
