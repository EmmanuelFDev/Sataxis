using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileStructureRoleTechnicalRoleConfiguration : IEntityTypeConfiguration<AgileStructureRoleTechnicalRole>
{
    public void Configure(
        EntityTypeBuilder<AgileStructureRoleTechnicalRole> builder
    )
    {
        builder.ToTable("AgileStructureRoleTechnicalRole");
        builder.HasKey(x => x.Id).HasName("PK_AgileStructureRoleTechnicalRole");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.HasQueryFilter(x => !x.AgileStructureRoleConfiguration!.IsDeleted);
        builder.HasIndex(x => new { x.AgileStructureRoleConfigurationId, x.TechnicalRoleId })
            .IsUnique()
            .HasDatabaseName("UX_AgileStructureRoleTechnicalRole");
        builder.HasOne(x => x.AgileStructureRoleConfiguration)
            .WithMany(x => x.TechnicalRoleLinks)
            .HasForeignKey(x => x.AgileStructureRoleConfigurationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleTechnicalRole_AgileStructureRoleConfiguration");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany(x => x.AgileStructureRoleLinks)
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleTechnicalRole_TechnicalRole");
    }
}

