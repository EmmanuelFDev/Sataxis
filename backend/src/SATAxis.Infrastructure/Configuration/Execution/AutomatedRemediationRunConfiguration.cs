using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class AutomatedRemediationRunConfiguration : IEntityTypeConfiguration<AutomatedRemediationRun>
{
    public void Configure(
        EntityTypeBuilder<AutomatedRemediationRun> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasIndex(x => x.AccessRemediationTaskId);
        builder.HasIndex(x => x.ConnectorId);
        builder.HasOne(x => x.AccessRemediationTask)
            .WithMany(x => x.AutomatedRuns)
            .HasForeignKey(x => x.AccessRemediationTaskId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AutomatedRemediationRun_AccessRemediationTask");
        builder.HasOne(x => x.Connector)
            .WithMany()
            .HasForeignKey(x => x.ConnectorId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AutomatedRemediationRun_Connector");
    }
}

