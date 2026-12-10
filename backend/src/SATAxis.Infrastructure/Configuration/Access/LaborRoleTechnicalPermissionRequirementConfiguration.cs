using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class LaborRoleTechnicalPermissionRequirementConfiguration : IEntityTypeConfiguration<LaborRoleTechnicalPermissionRequirement>
{
    public void Configure(
        EntityTypeBuilder<LaborRoleTechnicalPermissionRequirement> builder
    )
    {
        builder.ToTable("LaborRoleTechnicalPermissionRequirement");
        builder.HasIndex(x => new { x.LaborRoleId, x.TechnicalPermissionId }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder.HasOne(x => x.LaborRole)
            .WithMany(x => x.TechnicalPermissionRequirements)
            .HasForeignKey(x => x.LaborRoleId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany(x => x.LaborRoleRequirements)
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

