using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccountTechnicalPermissionAssignmentConfiguration : IEntityTypeConfiguration<AccountTechnicalPermissionAssignment>
{
    public void Configure(
        EntityTypeBuilder<AccountTechnicalPermissionAssignment> builder
    )
    {
        builder.Property(x => x.SourceSummary).HasMaxLength(1024);
        builder.Property(x => x.DesiredState).HasMaxLength(32);
        builder.Property(x => x.ObservedState).HasMaxLength(32);
        builder.Property(x => x.EvidenceReference).HasMaxLength(512);
        builder.HasIndex(x => new { x.AccountId, x.TechnicalPermissionId }).IsUnique();
        builder
            .HasIndex(x => new { x.TechnicalPermissionId, x.IsDeleted, x.ObservedState, x.AccountId })
            .HasDatabaseName("IX_AccountTechnicalPermissionAssignment_TechnicalPermission_Search");
        builder.HasIndex(x => x.ApplicationConnectorAccountRecipientId);
        builder.HasOne(x => x.Account)
            .WithMany(x => x.TechnicalPermissionAssignments)
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalPermissionAssignment_Account");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalPermissionAssignment_TechnicalPermission");
        builder.HasOne(x => x.ApplicationConnectorAccountRecipient)
            .WithMany(x => x.TechnicalPermissionAssignments)
            .HasForeignKey(x => x.ApplicationConnectorAccountRecipientId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalPermissionAssignment_ApplicationConnectorAccountRecipient");
    }
}

