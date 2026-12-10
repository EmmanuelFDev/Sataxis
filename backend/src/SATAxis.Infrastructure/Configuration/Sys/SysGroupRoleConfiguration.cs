using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Sys;

public sealed class SysGroupRoleConfiguration : IEntityTypeConfiguration<SysGroupRole>
{
    public void Configure(
        EntityTypeBuilder<SysGroupRole> builder
    )
    {
        builder.HasIndex(x => new { x.SysGroupId, x.SysRoleId }).IsUnique();
        builder.HasIndex(x => x.SysRoleId);
        builder.HasOne(x => x.SysGroup)
            .WithMany(x => x.GroupRoles)
            .HasForeignKey(x => x.SysGroupId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SysGroupRole_SysGroup_SysGroupId");
        builder.HasOne(x => x.SysRole)
            .WithMany(x => x.GroupRoles)
            .HasForeignKey(x => x.SysRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SysGroupRole_SysRole_SysRoleId");
    }
}

