using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ScheduledJobRunConfiguration : IEntityTypeConfiguration<ScheduledJobRun>
{
    public void Configure(
        EntityTypeBuilder<ScheduledJobRun> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasOne(x => x.ScheduledJob)
            .WithMany(x => x.Runs)
            .HasForeignKey(x => x.ScheduledJobId)
            .OnDelete(DeleteBehavior.NoAction)
            .IsRequired();

        builder.HasIndex(x => x.ScheduledJobId);
    }
}

