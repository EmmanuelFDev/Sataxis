using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class ConnectorOperationConfigurationConfiguration : IEntityTypeConfiguration<ConnectorOperationConfiguration>
{
    public void Configure(
        EntityTypeBuilder<ConnectorOperationConfiguration> builder
    )
    {
        builder.Property(x => x.OperationType).HasMaxLength(32);
        builder.Property(x => x.ExecutionMode).HasMaxLength(32);
        builder.Property(x => x.IdempotencyMode).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasOne(x => x.Connector)
            .WithMany(x => x.OperationConfigurations)
            .HasForeignKey(x => x.ConnectorId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => new { x.ConnectorId, x.OperationType })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_ConnectorOperationConfiguration_TimeoutSeconds", "[TimeoutSeconds] >= 5 AND [TimeoutSeconds] <= 3600");
            table.HasCheckConstraint("CK_ConnectorOperationConfiguration_MaxRetries", "[MaxRetries] >= 0 AND [MaxRetries] <= 10");
        });
    }
}
