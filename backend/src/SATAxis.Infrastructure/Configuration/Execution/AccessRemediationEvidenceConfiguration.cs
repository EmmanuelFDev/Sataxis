using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class AccessRemediationEvidenceConfiguration : IEntityTypeConfiguration<AccessRemediationEvidence>
{
    public void Configure(
        EntityTypeBuilder<AccessRemediationEvidence> builder
    )
    {
        builder.HasIndex(x => x.AccessRemediationTaskId);
        builder.HasOne(x => x.AccessRemediationTask)
            .WithMany(x => x.Evidence)
            .HasForeignKey(x => x.AccessRemediationTaskId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccessRemediationEvidence_AccessRemediationTask");
    }
}

