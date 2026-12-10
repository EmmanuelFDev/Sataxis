using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class BusinessApplicationConnectorConfiguration : IEntityTypeConfiguration<BusinessApplicationConnector>
{
    public void Configure(
        EntityTypeBuilder<BusinessApplicationConnector> builder
    )
    {
        builder.ToTable("BusinessApplicationConnector");
        builder.Property(x => x.ExternalApplicationIdentifier).HasMaxLength(128).IsRequired()
            .UseCollation("Latin1_General_100_BIN2");
        builder
            .HasIndex(x => new { x.BusinessApplicationId, x.ConnectorId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder
            .HasIndex(x => new { x.ConnectorId, x.ExternalApplicationIdentifier })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [ExternalApplicationIdentifier] <> N''");
        builder
            .HasIndex(x => new { x.ConnectorId, x.IsDeleted })
            .HasDatabaseName("IX_BusinessApplicationConnector_Connector")
            .IncludeProperties(x => x.BusinessApplicationId);
        builder.HasOne(x => x.BusinessApplication)
            .WithMany(x => x.ConnectorLinks)
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_BusinessApplicationConnector_BusinessApplication");
        builder.HasOne(x => x.Connector)
            .WithMany(x => x.BusinessApplicationConnectors)
            .HasForeignKey(x => x.ConnectorId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_BusinessApplicationConnector_Connector");
    }
}

