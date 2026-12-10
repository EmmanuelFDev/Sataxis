using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileStructureRoleTechnicalPermissionConfiguration : IEntityTypeConfiguration<AgileStructureRoleTechnicalPermission>
{
    public void Configure(
        EntityTypeBuilder<AgileStructureRoleTechnicalPermission> builder
    )
    {
        builder.ToTable("AgileStructureRoleTechnicalPermission");
        builder.HasKey(x => x.Id).HasName("PK_AgileStructureRoleTechnicalPermission");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.HasQueryFilter(x => !x.AgileStructureRoleConfiguration!.IsDeleted);
        builder.HasIndex(x => new { x.AgileStructureRoleConfigurationId, x.TechnicalPermissionId })
            .IsUnique()
            .HasDatabaseName("UX_AgileStructureRoleTechnicalPermission");
        builder.HasOne(x => x.AgileStructureRoleConfiguration)
            .WithMany(x => x.TechnicalPermissionLinks)
            .HasForeignKey(x => x.AgileStructureRoleConfigurationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleTechnicalPermission_AgileStructureRoleConfiguration");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany(x => x.AgileStructureRoleLinks)
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleTechnicalPermission_TechnicalPermission");
    }
}

