using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Connectors;

public sealed class DetectedTechnicalAccessConfiguration : IEntityTypeConfiguration<DetectedTechnicalAccess>
{
    public void Configure(
        EntityTypeBuilder<DetectedTechnicalAccess> builder
    )
    {
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_DetectedTechnicalAccess_SingleTarget",
            "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL"));
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.PersonId);
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasIndex(x => new { x.ConnectorRunId, x.TechnicalAccessCode });
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder.HasOne(x => x.ConnectorRun)
            .WithMany(x => x.DetectedTechnicalAccesses)
            .HasForeignKey(x => x.ConnectorRunId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedTechnicalAccess_ConnectorRun");
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedTechnicalAccess_Account");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedTechnicalAccess_TechnicalRole");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedTechnicalAccess_TechnicalPermission");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedTechnicalAccess_Person");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedTechnicalAccess_TechnicalPlatform");
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_DetectedTechnicalAccess_BusinessApplication");
    }
}

