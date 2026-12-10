using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccountTechnicalRoleAssignmentConfiguration : IEntityTypeConfiguration<AccountTechnicalRoleAssignment>
{
    public void Configure(
        EntityTypeBuilder<AccountTechnicalRoleAssignment> builder
    )
    {
        builder.Property(x => x.SourceSummary).HasMaxLength(1024);
        builder.Property(x => x.DesiredState).HasMaxLength(32);
        builder.Property(x => x.ObservedState).HasMaxLength(32);
        builder.Property(x => x.EvidenceReference).HasMaxLength(512);
        builder.HasIndex(x => new { x.AccountId, x.TechnicalRoleId }).IsUnique();
        builder
            .HasIndex(x => new { x.TechnicalRoleId, x.IsDeleted, x.ObservedState, x.AccountId })
            .HasDatabaseName("IX_AccountTechnicalRoleAssignment_TechnicalRole_Search");
        builder.HasIndex(x => x.ApplicationConnectorAccountRecipientId);
        builder.HasOne(x => x.Account)
            .WithMany(x => x.TechnicalRoleAssignments)
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalRoleAssignment_Account");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalRoleAssignment_TechnicalRole");
        builder.HasOne(x => x.ApplicationConnectorAccountRecipient)
            .WithMany(x => x.TechnicalRoleAssignments)
            .HasForeignKey(x => x.ApplicationConnectorAccountRecipientId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AccountTechnicalRoleAssignment_ApplicationConnectorAccountRecipient");
    }
}

