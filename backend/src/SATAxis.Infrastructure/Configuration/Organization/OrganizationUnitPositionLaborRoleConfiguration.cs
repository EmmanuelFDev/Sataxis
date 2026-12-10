using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class OrganizationUnitPositionLaborRoleConfiguration : IEntityTypeConfiguration<OrganizationUnitPositionLaborRole>
{
    public void Configure(
        EntityTypeBuilder<OrganizationUnitPositionLaborRole> builder
    )
    {
        builder.ToTable("OrganizationUnitPositionLaborRole");
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Active");
        builder
            .HasIndex(x => new { x.OrganizationUnitPositionId, x.LaborRoleId })
            .IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasOne(x => x.OrganizationUnitPosition)
            .WithMany(x => x.LaborRoleAssignments)
            .HasForeignKey(x => x.OrganizationUnitPositionId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.LaborRole)
            .WithMany(x => x.OrganizationUnitPositionLaborRoles)
            .HasForeignKey(x => x.LaborRoleId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

