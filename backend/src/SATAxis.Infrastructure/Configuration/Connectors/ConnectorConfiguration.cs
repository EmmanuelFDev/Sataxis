using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class ConnectorConfiguration : IEntityTypeConfiguration<Connector>
{
    public void Configure(
        EntityTypeBuilder<Connector> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(180);
        builder.HasIndex(x => x.Code).IsUnique();
        builder.Property(x => x.CreationPending).HasDefaultValue(false);
        builder.HasIndex(x => x.TechnicalConnectionId);
        builder.HasOne(x => x.TechnicalOwnerPerson).WithMany().HasForeignKey(x => x.TechnicalOwnerPersonId).OnDelete(DeleteBehavior.NoAction);
        builder.Navigation(x => x.TechnicalOwnerPerson).AutoInclude();
        builder.HasOne(x => x.TechnicalConnection)
            .WithMany(x => x.Connectors)
            .HasForeignKey(x => x.TechnicalConnectionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Connector_TechnicalConnection");
        builder.Navigation(x => x.TechnicalConnection).AutoInclude();
    }
}

