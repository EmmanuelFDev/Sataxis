using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class PersonOrganizationalMovementConfiguration : IEntityTypeConfiguration<PersonOrganizationalMovement>
{
    public void Configure(EntityTypeBuilder<PersonOrganizationalMovement> builder)
    {
        builder.ToTable("PersonOrganizationalMovement", table => table.HasCheckConstraint(
            "CK_PersonOrganizationalMovement_Period", "[RequestedReturnAt] IS NULL OR [RequestedReturnAt] > [RequestedStartAt]"));
        builder.Property(x => x.OriginalClosureReason).HasMaxLength(32);
        builder.Property(x => x.Reason).HasMaxLength(4000);
        builder.HasIndex(x => new { x.PersonId, x.RequestedStartAt });
        builder.HasIndex(x => x.PreparationQueueItemId).IsUnique();
        builder.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.SourceAssignment).WithMany().HasForeignKey(x => x.SourceAssignmentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.TargetAssignment).WithMany().HasForeignKey(x => x.TargetAssignmentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.ReturnAssignment).WithMany().HasForeignKey(x => x.ReturnAssignmentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.PreparationQueueItem).WithMany().HasForeignKey(x => x.PreparationQueueItemId).OnDelete(DeleteBehavior.NoAction);
    }
}
