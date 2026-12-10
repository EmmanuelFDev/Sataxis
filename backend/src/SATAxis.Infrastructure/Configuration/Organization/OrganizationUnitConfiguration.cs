using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class OrganizationUnitConfiguration : IEntityTypeConfiguration<OrganizationUnit>
{
    public void Configure(
        EntityTypeBuilder<OrganizationUnit> builder
    )
    {
        builder.Property(x => x.Code).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(220);
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Active");
        builder.Property(x => x.Description).HasMaxLength(1000).HasDefaultValue(string.Empty);
        builder.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.OrganizationUnitTypeId);
        builder.HasIndex(x => x.CompanyId);
        builder.HasIndex(x => x.ParentOrganizationUnitId);
        builder.HasIndex(x => x.ResponsiblePersonId);
        builder.HasOne(x => x.Company)
            .WithMany(x => x.OrganizationUnits)
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.OrganizationUnitType)
            .WithMany(x => x.OrganizationUnits)
            .HasForeignKey(x => x.OrganizationUnitTypeId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.ParentOrganizationUnit)
            .WithMany(x => x.ChildOrganizationUnits)
            .HasForeignKey(x => x.ParentOrganizationUnitId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.ResponsiblePerson)
            .WithMany()
            .HasForeignKey(x => x.ResponsiblePersonId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

