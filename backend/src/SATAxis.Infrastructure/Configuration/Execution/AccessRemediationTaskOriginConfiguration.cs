using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration;

public sealed class AccessRemediationTaskOriginConfiguration : IEntityTypeConfiguration<AccessRemediationTaskOrigin>
{
    public void Configure(EntityTypeBuilder<AccessRemediationTaskOrigin> builder)
    {
        builder.ToTable("AccessRemediationTaskOrigin");
        builder.HasKey(x => x.Id).HasName("PK_AccessRemediationTaskOrigin");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => new { x.ExecutionQueueItemId, x.AccessRemediationTaskId })
            .IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.ExecutionQueueItemId);
        builder.HasIndex(x => x.AccessRemediationTaskId);
        builder.HasOne(x => x.ExecutionQueueItem).WithMany()
            .HasForeignKey(x => x.ExecutionQueueItemId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.AccessRemediationTask).WithMany()
            .HasForeignKey(x => x.AccessRemediationTaskId).OnDelete(DeleteBehavior.NoAction);
    }
}
