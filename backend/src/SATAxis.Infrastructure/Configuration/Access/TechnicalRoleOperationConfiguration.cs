using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class TechnicalRoleOperationConfiguration : IEntityTypeConfiguration<TechnicalRoleOperation>
{
    public void Configure(
        EntityTypeBuilder<TechnicalRoleOperation> builder
    )
    {
        builder.ToTable("TechnicalRoleOperation");
        builder.Property(x => x.OperationType).HasMaxLength(32);
        builder.Property(x => x.ConfigurationSource).HasMaxLength(32).HasDefaultValue(TechnicalRoleOperationConfigurationSources.Inherited);
        builder.Property(x => x.ExecutionMode).HasMaxLength(32);
        builder.Property(x => x.TargetScope).HasMaxLength(32);
        builder.Property(x => x.IdempotencyMode).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRoleOperation_OperationType",
            "[OperationType] IN (N'Query', N'Grant', N'Revoke', N'Verify', N'Rollback')"));
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRoleOperation_ConfigurationSource",
            "[ConfigurationSource] IN (N'Inherited', N'Override', N'Disabled')"));
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRoleOperation_ExecutionMode",
            "[ExecutionMode] IS NULL OR [ExecutionMode] = N'Automatic'"));
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRoleOperation_SourceMode",
            "([ConfigurationSource] = N'Override' AND [ExecutionMode] IS NOT NULL) OR ([ConfigurationSource] <> N'Override' AND [ExecutionMode] IS NULL)"));
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRoleOperation_TargetScope",
            "[TargetScope] IS NULL OR [TargetScope] IN (N'RoleOnly', N'ContentsOnly', N'RoleAndContents')"));
        builder.HasOne(x => x.TechnicalRole)
            .WithMany(x => x.Operations)
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => new { x.TechnicalRoleId, x.OperationType })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
    }
}
