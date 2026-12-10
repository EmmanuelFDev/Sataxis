using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Sys;

public sealed class SysUserRoleConfiguration : IEntityTypeConfiguration<SysUserRole>
{
    public void Configure(
        EntityTypeBuilder<SysUserRole> builder
    )
    {
        builder.HasIndex(x => new { x.SysUserId, x.SysRoleId }).IsUnique();
        builder.HasIndex(x => x.SysRoleId);
        builder.HasOne(x => x.SysUser)
            .WithMany(x => x.UserRoles)
            .HasForeignKey(x => x.SysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SysUserRole_SysUser_SysUserId");
        builder.HasOne(x => x.SysRole)
            .WithMany(x => x.UserRoles)
            .HasForeignKey(x => x.SysRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SysUserRole_SysRole_SysRoleId");
    }
}

