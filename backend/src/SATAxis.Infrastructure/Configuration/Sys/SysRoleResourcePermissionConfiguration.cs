using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Sys;

public sealed class SysRoleResourcePermissionConfiguration : IEntityTypeConfiguration<SysRoleResourcePermission>
{
    public void Configure(EntityTypeBuilder<SysRoleResourcePermission> builder)
    {
        builder.HasKey(x => new { x.SysRoleId, x.PermissionKey });
        builder.Property(x => x.PermissionKey).HasMaxLength(160);
        builder.Property(x => x.GrantedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.SysRoleId).OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(x => !x.Role.IsDeleted && !x.Role.CreationPending);
        builder.HasOne<SysUser>().WithMany().HasForeignKey(x => x.GrantedBySysUserId).OnDelete(DeleteBehavior.SetNull);
    }
}
