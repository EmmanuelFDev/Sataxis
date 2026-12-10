using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccountDiscoveryObservationConfiguration : IEntityTypeConfiguration<AccountDiscoveryObservation>
{
    public void Configure(EntityTypeBuilder<AccountDiscoveryObservation> builder)
    {
        builder.Property(x => x.ExternalAccountId).HasMaxLength(512).UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.AccountName).HasMaxLength(4096);
        builder.Property(x => x.DependencyRevision).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasIndex(x => new { x.AccountDiscoveryExecutionId, x.ExternalAccountId }).IsUnique();
        builder.HasOne(x => x.AccountDiscoveryExecution).WithMany().HasForeignKey(x => x.AccountDiscoveryExecutionId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.AccountOwnershipResolution).WithMany().HasForeignKey(x => x.AccountOwnershipResolutionId).OnDelete(DeleteBehavior.NoAction);
    }
}
