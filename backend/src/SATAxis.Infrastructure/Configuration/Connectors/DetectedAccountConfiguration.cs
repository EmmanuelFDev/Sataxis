using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class DetectedAccountConfiguration : IEntityTypeConfiguration<DetectedAccount>
{
    public void Configure(
        EntityTypeBuilder<DetectedAccount> builder
    )
    {
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.PersonId);
        builder.HasIndex(x => new { x.ConnectorRunId, x.Username });
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedAccount_Account");
        builder.HasOne(x => x.ConnectorRun)
            .WithMany(x => x.DetectedAccounts)
            .HasForeignKey(x => x.ConnectorRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedAccount_ConnectorRun");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedAccount_Person");
    }
}

