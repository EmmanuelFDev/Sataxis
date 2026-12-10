using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class SapRoleWriteAttemptConfiguration : IEntityTypeConfiguration<SapRoleWriteAttempt>
{
    public void Configure(EntityTypeBuilder<SapRoleWriteAttempt> builder)
    {
        builder.ToTable("SapRoleWriteAttempt");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AccountName).HasMaxLength(12).IsRequired();
        builder.Property(x => x.SapClient).HasMaxLength(3).IsRequired();
        builder.Property(x => x.TargetFingerprint).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ResolutionJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.AccessRemediationTaskId).IsUnique();
        builder.HasIndex(x => new { x.AccountName, x.ResolvedAt });
        builder.HasOne(x => x.AccessRemediationTask).WithMany().HasForeignKey(x => x.AccessRemediationTaskId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ExecutionQueueItem>().WithMany().HasForeignKey(x => x.RecoveryExecutionQueueItemId).OnDelete(DeleteBehavior.NoAction);
    }
}
