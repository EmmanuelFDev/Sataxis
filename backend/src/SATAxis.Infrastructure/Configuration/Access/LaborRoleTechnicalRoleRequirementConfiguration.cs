using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class LaborRoleTechnicalRoleRequirementConfiguration : IEntityTypeConfiguration<LaborRoleTechnicalRoleRequirement>
{
    public void Configure(
        EntityTypeBuilder<LaborRoleTechnicalRoleRequirement> builder
    )
    {
        builder.ToTable("LaborRoleTechnicalRoleRequirement");
        builder.HasIndex(x => new { x.LaborRoleId, x.TechnicalRoleId }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasOne(x => x.LaborRole)
            .WithMany(x => x.TechnicalRoleRequirements)
            .HasForeignKey(x => x.LaborRoleId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.TechnicalRole)
            .WithMany(x => x.LaborRoleRequirements)
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

