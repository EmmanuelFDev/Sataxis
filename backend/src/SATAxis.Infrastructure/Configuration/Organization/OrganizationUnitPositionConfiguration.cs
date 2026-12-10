using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class OrganizationUnitPositionConfiguration : IEntityTypeConfiguration<OrganizationUnitPosition>
{
    public void Configure(
        EntityTypeBuilder<OrganizationUnitPosition> builder
    )
    {
        builder.HasIndex(x => x.OrganizationUnitId);
        builder
            .HasIndex(x => new { x.OrganizationUnitId, x.PositionId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder.HasOne(x => x.OrganizationUnit)
            .WithMany(x => x.OrganizationUnitPositions)
            .HasForeignKey(x => x.OrganizationUnitId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Position)
            .WithMany(x => x.OrganizationUnitPositions)
            .HasForeignKey(x => x.PositionId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

