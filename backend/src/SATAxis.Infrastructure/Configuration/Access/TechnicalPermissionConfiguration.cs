using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class TechnicalPermissionConfiguration : IEntityTypeConfiguration<TechnicalPermission>
{
    public void Configure(
        EntityTypeBuilder<TechnicalPermission> builder
    )
    {
        builder.Property(x => x.Criticality).HasMaxLength(32);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(180);
        builder.HasIndex(x => new { x.Name, x.Id }).HasDatabaseName("IX_TechnicalPermission_VisibleName")
            .HasFilter("[IsDeleted] = 0").IncludeProperties(x => new { x.Code, x.PublicId, x.BusinessApplicationId, x.ConnectorId, x.TechnicalAccessResourceId, x.Status, x.Criticality });
        builder.Property(x => x.AccessRight).HasMaxLength(32);
        builder.HasIndex(x => new { x.BusinessApplicationId, x.ConnectorId, x.Code }).IsUnique();
        builder.HasOne(x => x.BusinessApplication).WithMany(x => x.TechnicalPermissions).HasForeignKey(x => x.BusinessApplicationId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Connector).WithMany(x => x.TechnicalPermissions).HasForeignKey(x => x.ConnectorId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.TechnicalAccessResource).WithMany(x => x.TechnicalPermissions).HasForeignKey(x => x.TechnicalAccessResourceId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => x.ConnectorId).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.TechnicalAccessResourceId).HasFilter("[IsDeleted] = 0");
    }
}

