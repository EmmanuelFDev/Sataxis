using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Sys;

public sealed class SysRoleConfiguration : IEntityTypeConfiguration<SysRole>
{
    public void Configure(
        EntityTypeBuilder<SysRole> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(128);
        builder.Property(x => x.Name).HasMaxLength(256);
        builder.Property(x => x.SysMenuPermissionsJson).HasDefaultValue("{}");
        builder.Property(x => x.IsSystemRole).HasDefaultValue(false);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0 AND [Code] IS NOT NULL AND [Code] <> N''");
    }
}

