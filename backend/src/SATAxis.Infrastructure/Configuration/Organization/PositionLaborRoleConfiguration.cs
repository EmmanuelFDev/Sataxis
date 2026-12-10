using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class PositionLaborRoleConfiguration : IEntityTypeConfiguration<PositionLaborRole>
{
    public void Configure(
        EntityTypeBuilder<PositionLaborRole> builder
    )
    {
        builder.ToTable("PositionLaborRole");
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Active");
        builder.HasIndex(x => new { x.PositionId, x.LaborRoleId }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder
            .HasIndex(x => new { x.LaborRoleId, x.IsDeleted, x.Status, x.PositionId })
            .HasDatabaseName("IX_PositionLaborRole_LaborRole_Search");
        builder.HasOne(x => x.Position)
            .WithMany(x => x.PositionLaborRoles)
            .HasForeignKey(x => x.PositionId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.LaborRole)
            .WithMany(x => x.PositionLaborRoles)
            .HasForeignKey(x => x.LaborRoleId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

