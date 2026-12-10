using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class LaborRoleConfiguration : IEntityTypeConfiguration<LaborRole>
{
    public void Configure(
        EntityTypeBuilder<LaborRole> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Criticality).HasMaxLength(32);
        builder.ToTable("LaborRole");
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.Name).HasFilter("[IsDeleted] = 0");
    }
}

