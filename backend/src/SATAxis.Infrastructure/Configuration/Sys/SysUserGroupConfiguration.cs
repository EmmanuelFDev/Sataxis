using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Sys;

public sealed class SysUserGroupConfiguration : IEntityTypeConfiguration<SysUserGroup>
{
    public void Configure(
        EntityTypeBuilder<SysUserGroup> builder
    )
    {
        builder.Property(x => x.Source).HasMaxLength(64).HasDefaultValue(SysGroupSources.Internal);
        builder.HasIndex(x => new { x.SysUserId, x.SysGroupId }).IsUnique();
        builder.HasIndex(x => x.SysGroupId);
        builder.HasOne(x => x.SysUser)
            .WithMany(x => x.UserGroups)
            .HasForeignKey(x => x.SysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SysUserGroup_SysUser_SysUserId");
        builder.HasOne(x => x.SysGroup)
            .WithMany(x => x.UserGroups)
            .HasForeignKey(x => x.SysGroupId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SysUserGroup_SysGroup_SysGroupId");
    }
}

