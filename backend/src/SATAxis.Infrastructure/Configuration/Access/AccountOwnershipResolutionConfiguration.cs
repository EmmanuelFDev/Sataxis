using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccountOwnershipResolutionConfiguration : IEntityTypeConfiguration<AccountOwnershipResolution>
{
    public void Configure(EntityTypeBuilder<AccountOwnershipResolution> builder)
    {
        builder.Property(x => x.Reason).HasMaxLength(4000);
        builder.Property(x => x.DependencyRevision).HasMaxLength(64);
        builder.HasOne(x => x.AccountDiscoveryObservation).WithMany().HasForeignKey(x => x.AccountDiscoveryObservationId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.DecidedBySysUser).WithMany().HasForeignKey(x => x.DecidedBySysUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
