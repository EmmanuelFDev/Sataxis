using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class ConnectorRunConfiguration : IEntityTypeConfiguration<ConnectorRun>
{
    public void Configure(
        EntityTypeBuilder<ConnectorRun> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasIndex(x => x.RunNumber).IsUnique();
        builder.Property(x => x.TechnicalConnectionType).HasMaxLength(128);
        builder.Property(x => x.ConnectionConfigurationFingerprint).HasMaxLength(64);
        builder.Property(x => x.OperationalConfigurationFingerprint).HasMaxLength(64);
        builder.HasIndex(x => x.ConnectorId);
        builder.HasIndex(x => x.TechnicalConnectionId);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasOne(x => x.Connector)
            .WithMany(x => x.Runs)
            .HasForeignKey(x => x.ConnectorId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ConnectorRun_Connector");
        builder.HasOne(x => x.TechnicalConnection)
            .WithMany(x => x.Runs)
            .HasForeignKey(x => x.TechnicalConnectionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ConnectorRun_TechnicalConnection");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ConnectorRun_TechnicalPlatform");
    }
}

