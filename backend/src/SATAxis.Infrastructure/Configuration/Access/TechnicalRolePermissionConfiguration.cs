using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class TechnicalRolePermissionConfiguration : IEntityTypeConfiguration<TechnicalRolePermission>
{
    public void Configure(
        EntityTypeBuilder<TechnicalRolePermission> builder
    )
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.HasQueryFilter(x => !x.TechnicalRole!.IsDeleted
            && !x.TechnicalPermission!.IsDeleted);
        builder.HasOne(x => x.TechnicalRole)
            .WithMany(x => x.PermissionLinks)
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany(x => x.RoleLinks)
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => new { x.TechnicalRoleId, x.TechnicalPermissionId })
            .IsUnique();
        builder.HasIndex(x => x.TechnicalPermissionId);
    }
}

