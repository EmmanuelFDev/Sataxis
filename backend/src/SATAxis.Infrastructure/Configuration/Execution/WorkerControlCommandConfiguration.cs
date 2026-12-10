using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class WorkerControlCommandConfiguration : IEntityTypeConfiguration<WorkerControlCommand>
{
    public void Configure(
        EntityTypeBuilder<WorkerControlCommand> builder
    )
    {
        builder.Property(x => x.CommandType).HasMaxLength(128);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.TargetWorkerName).HasMaxLength(256);
        builder.HasIndex(x => x.RequestedBySysUserId);
        builder.HasIndex(x => new { x.Status, x.RequestedAt }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.CommandType, x.Status }).HasFilter("[IsDeleted] = 0");
        builder.HasOne(x => x.RequestedBySysUser)
            .WithMany()
            .HasForeignKey(x => x.RequestedBySysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_WorkerControlCommand_RequestedBySysUser");
    }
}

