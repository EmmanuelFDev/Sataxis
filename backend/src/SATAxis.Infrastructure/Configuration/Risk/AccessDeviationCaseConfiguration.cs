using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Risk;

public sealed class AccessDeviationCaseConfiguration : IEntityTypeConfiguration<AccessDeviationCase>
{
    public void Configure(EntityTypeBuilder<AccessDeviationCase> builder)
    {
        builder.Property(x => x.IdentityKey).HasMaxLength(64);
        builder.Property(x => x.TargetKey).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(40);
        builder.Property(x => x.Category).HasMaxLength(20);
        builder.Property(x => x.ComparisonResult).HasMaxLength(40);
        builder.HasIndex(x => x.IdentityKey).IsUnique();
        builder.HasIndex(x => x.TargetKey);
        builder.HasIndex(x => new { x.CompanyId, x.Status });
        builder.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SysUser>().WithMany().HasForeignKey(x => x.AssignedSysUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
