using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccountTechnicalConnectionConfiguration : IEntityTypeConfiguration<AccountTechnicalConnection>
{
    public void Configure(
        EntityTypeBuilder<AccountTechnicalConnection> builder
    )
    {
        builder.ToTable("AccountTechnicalConnection");
        builder.Property(x => x.ExternalAccountId).HasMaxLength(512).UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.ExternalAccountIdType).HasMaxLength(128);
        builder.Property(x => x.ExternalScope).HasMaxLength(128);
        builder.Property(x => x.ObservedAccountName).HasMaxLength(450);
        builder.Property(x => x.ObservedStatus).HasMaxLength(128);
        builder.Property(x => x.ResolutionStatus).HasMaxLength(64);
        builder.Property(x => x.Source).HasMaxLength(64);
        builder.Property(x => x.LastOperationStatus).HasMaxLength(64);

        builder
            .HasIndex(x => new { x.AccountId, x.ConnectorId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder
            .HasIndex(x => new { x.ConnectorId, x.ExternalScope, x.ExternalAccountIdType, x.ExternalAccountId })
            .IsUnique()
            .HasDatabaseName("IX_AccountTechnicalConnection_ExternalIdentity")
            .HasFilter("[IsDeleted] = 0 AND [ExternalAccountId] IS NOT NULL");

        builder.HasOne(x => x.Account)
            .WithMany(x => x.AccountTechnicalConnections)
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalConnection_Account");
        builder.HasOne(x => x.TechnicalConnection)
            .WithMany(x => x.AccountTechnicalConnections)
            .HasForeignKey(x => x.TechnicalConnectionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalConnection_TechnicalConnection");
        builder.HasOne(x => x.Connector)
            .WithMany()
            .HasForeignKey(x => new { x.ConnectorId, x.TechnicalConnectionId })
            .HasPrincipalKey(x => new { x.Id, x.TechnicalConnectionId })
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalConnection_Connector");
    }
}
