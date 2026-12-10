using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class TechnicalRoleConfiguration : IEntityTypeConfiguration<TechnicalRole>
{
    public void Configure(
        EntityTypeBuilder<TechnicalRole> builder
    )
    {
        builder.Property(x => x.Criticality).HasMaxLength(32);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(180);
        builder.HasIndex(x => new { x.Name, x.Id }).HasDatabaseName("IX_TechnicalRole_VisibleName")
            .HasFilter("[IsDeleted] = 0").IncludeProperties(x => new { x.Code, x.PublicId, x.BusinessApplicationId, x.ConnectorId, x.MaterializationMode, x.Status, x.Criticality });
        builder.ToTable("TechnicalRole");
        builder.Property(x => x.Action).HasMaxLength(64);
        builder.Property(x => x.AccessRight).HasMaxLength(32);
        builder.Property(x => x.MaterializationMode).HasMaxLength(32).HasDefaultValue(TechnicalRoleMaterializationModes.LogicalContainer);
        builder.Property(x => x.DefaultTargetScope).HasMaxLength(32).HasDefaultValue(TechnicalRoleOperationTargetScopes.ContentsOnly);
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRole_MaterializationMode",
            "[MaterializationMode] IN (N'LogicalContainer', N'PlatformEntitlement')"));
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRole_DefaultTargetScope",
            "[DefaultTargetScope] IN (N'RoleOnly', N'ContentsOnly', N'RoleAndContents')"));
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRole_LogicalContainerScope",
            "[MaterializationMode] <> N'LogicalContainer' OR [DefaultTargetScope] = N'ContentsOnly'"));
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRole_PhysicalDestination",
            "([MaterializationMode] = N'LogicalContainer' AND [BusinessApplicationId] IS NULL AND [ConnectorId] IS NULL) OR ([MaterializationMode] = N'PlatformEntitlement' AND [BusinessApplicationId] IS NOT NULL AND [ConnectorId] IS NOT NULL)"));
        builder.HasIndex(x => new { x.BusinessApplicationId, x.ConnectorId, x.Code }).IsUnique()
            .HasFilter("[MaterializationMode] = N'PlatformEntitlement'");
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[MaterializationMode] = N'LogicalContainer'");
        builder.HasOne(x => x.BusinessApplication).WithMany(x => x.TechnicalRoles).HasForeignKey(x => x.BusinessApplicationId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Connector).WithMany(x => x.TechnicalRoles).HasForeignKey(x => x.ConnectorId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.TechnicalAccessResource).WithMany(x => x.TechnicalRoles).HasForeignKey(x => x.TechnicalAccessResourceId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => x.ConnectorId).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.TechnicalAccessResourceId).HasFilter("[IsDeleted] = 0");
    }
}

