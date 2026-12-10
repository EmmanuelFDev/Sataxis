using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccountTechnicalRoleAssignmentSourceConfiguration : IEntityTypeConfiguration<AccountTechnicalRoleAssignmentSource>
{
    public void Configure(
        EntityTypeBuilder<AccountTechnicalRoleAssignmentSource> builder
    )
    {
        builder.Property(x => x.SourceCategory).HasMaxLength(32);
        builder.Property(x => x.SourceType).HasMaxLength(128);
        builder.Property(x => x.SourceReference).HasMaxLength(256);
        builder.Property(x => x.SourceRouteKey).HasMaxLength(256);
        builder.Property(x => x.SourceName).HasMaxLength(256);
        builder.Property(x => x.Reason).HasMaxLength(4000);
        builder.Property(x => x.ResolutionFingerprint).HasMaxLength(128);
        builder.Property(x => x.ClosureReason).HasMaxLength(4000);
        builder.Property(x => x.Status).HasMaxLength(32);
        builder.Property(x => x.EvidenceReference).HasMaxLength(512);
        builder.HasIndex(x => new
            {
                x.AccountTechnicalRoleAssignmentId,
                x.SourceCategory,
                x.SourceType,
                x.SourceReference,
                x.SourceRouteKey
            })
            .IsUnique()
            .HasDatabaseName("IX_ATRAS_OpenSourceRoute")
            .HasFilter("[IsDeleted] = 0 AND [ClosedAt] IS NULL");
        builder.HasIndex(x => new
            {
                x.AccountTechnicalRoleAssignmentId,
                x.SourceCategory,
                x.Status,
                x.ValidUntil
            });
        builder.HasIndex(x => x.RequestedTechnicalRoleId);
        builder.HasOne(x => x.AccountTechnicalRoleAssignment)
            .WithMany(x => x.Sources)
            .HasForeignKey(x => x.AccountTechnicalRoleAssignmentId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.RequestedTechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.RequestedTechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalRoleAssignmentSource_RequestedTechnicalRole");
    }
}
