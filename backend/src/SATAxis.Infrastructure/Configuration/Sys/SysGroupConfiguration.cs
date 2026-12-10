using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Sys;

public sealed class SysGroupConfiguration : IEntityTypeConfiguration<SysGroup>
{
    public void Configure(
        EntityTypeBuilder<SysGroup> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(128);
        builder.Property(x => x.Name).HasMaxLength(256);
        builder.Property(x => x.GroupSource).HasMaxLength(64);
        builder.Property(x => x.ExternalAccountName).HasMaxLength(512);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0 AND [Code] IS NOT NULL AND [Code] <> N''");
        builder.HasIndex(x => x.ExternalAccountName).IsUnique().HasFilter("[IsDeleted] = 0 AND [ExternalAccountName] IS NOT NULL AND [ExternalAccountName] <> N''");
    }
}

