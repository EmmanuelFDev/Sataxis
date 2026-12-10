using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class ApplicationConnectorAccountRecipientConfiguration : IEntityTypeConfiguration<ApplicationConnectorAccountRecipient>
{
    public void Configure(
        EntityTypeBuilder<ApplicationConnectorAccountRecipient> builder
    )
    {
        builder.ToTable("ApplicationConnectorAccountRecipient");
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.SelectionSource).HasMaxLength(64);
        builder.Property(x => x.RetirementSnapshotJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.HasIndex(x => new { x.PersonId, x.BusinessApplicationConnectorId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.BusinessApplicationConnectorId, x.IsDeleted, x.Status });
        builder.HasIndex(x => new { x.AccountTechnicalConnectionId, x.IsDeleted });
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ApplicationConnectorAccountRecipient_Person");
        builder.HasOne(x => x.BusinessApplicationConnector)
            .WithMany(x => x.AccountRecipients)
            .HasForeignKey(x => x.BusinessApplicationConnectorId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ApplicationConnectorAccountRecipient_BusinessApplicationConnector");
        builder.HasOne(x => x.AccountTechnicalConnection)
            .WithMany(x => x.AccountRecipients)
            .HasForeignKey(x => x.AccountTechnicalConnectionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_ApplicationConnectorAccountRecipient_AccountTechnicalConnection");
    }
}
