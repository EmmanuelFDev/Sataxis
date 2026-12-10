using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class TechnicalRoleCompositionConfiguration : IEntityTypeConfiguration<TechnicalRoleComposition>
{
    public void Configure(
        EntityTypeBuilder<TechnicalRoleComposition> builder
    )
    {
        builder.ToTable("TechnicalRoleComposition");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.HasQueryFilter(x => !x.ReceivingTechnicalRole!.IsDeleted
            && !x.ContributingTechnicalRole!.IsDeleted);
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TechnicalRoleComposition_DifferentRoles",
            "[ReceivingTechnicalRoleId] <> [ContributingTechnicalRoleId]"));
        builder.HasOne(x => x.ReceivingTechnicalRole)
            .WithMany(x => x.ReceivingCompositions)
            .HasForeignKey(x => x.ReceivingTechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.ContributingTechnicalRole)
            .WithMany(x => x.ContributingCompositions)
            .HasForeignKey(x => x.ContributingTechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => new { x.ReceivingTechnicalRoleId, x.ContributingTechnicalRoleId }).IsUnique();
        builder.HasIndex(x => x.ContributingTechnicalRoleId).IncludeProperties(x => x.ReceivingTechnicalRoleId);
    }
}

