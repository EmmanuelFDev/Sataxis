using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class DetectedIdentityConfiguration : IEntityTypeConfiguration<DetectedIdentity>
{
    public void Configure(
        EntityTypeBuilder<DetectedIdentity> builder
    )
    {
        builder.HasIndex(x => x.ConnectorRunId);
        builder.HasIndex(x => x.PersonId);
        builder.HasOne(x => x.ConnectorRun)
            .WithMany(x => x.DetectedIdentities)
            .HasForeignKey(x => x.ConnectorRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedIdentity_ConnectorRun");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedIdentity_Person");
    }
}

