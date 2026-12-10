using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class AccessRemediationApprovalConfiguration : IEntityTypeConfiguration<AccessRemediationApproval>
{
    public void Configure(
        EntityTypeBuilder<AccessRemediationApproval> builder
    )
    {
        builder.Property(x => x.Comment).HasMaxLength(2000);
        builder.HasIndex(x => x.AccessRemediationTaskId);
        builder.HasIndex(x => x.ApproverSysUserId);
        builder.HasIndex(x => new { x.AccessRemediationTaskId, x.ApproverSysUserId })
            .IsUnique().HasFilter("[IsDeleted] = 0 AND [ObligationId] IS NULL");
        builder.HasIndex(x => new { x.AccessRemediationTaskId, x.ObligationId })
            .IsUnique().HasFilter("[IsDeleted] = 0 AND [ObligationId] IS NOT NULL");
        builder.HasOne(x => x.AccessRemediationTask)
            .WithMany(x => x.Approvals)
            .HasForeignKey(x => x.AccessRemediationTaskId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationApproval_AccessRemediationTask_AccessRemediationTaskId");
        builder.HasOne(x => x.ApproverSysUser)
            .WithMany()
            .HasForeignKey(x => x.ApproverSysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationApproval_SysUser_ApproverSysUserId");
    }
}
