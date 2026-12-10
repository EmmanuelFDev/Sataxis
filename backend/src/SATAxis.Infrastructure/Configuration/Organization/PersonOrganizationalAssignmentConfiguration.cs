using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class PersonOrganizationalAssignmentConfiguration : IEntityTypeConfiguration<PersonOrganizationalAssignment>
{
    public void Configure(
        EntityTypeBuilder<PersonOrganizationalAssignment> builder
    )
    {
        builder.ToTable("PersonOrganizationalAssignment", table =>
        {
            table.HasCheckConstraint(
                "CK_PersonOrganizationalAssignment_ValidPeriod",
                "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
            table.HasCheckConstraint(
                "CK_PersonOrganizationalAssignment_ClosureReason",
                "[ClosureReason] IS NULL OR ([ValidTo] IS NOT NULL AND [ClosureReason] IN (N'Movement', N'ManualClosure', N'PrimaryChange'))");
        });
        builder.Property(x => x.IsPrimary).HasDefaultValue(false);
        builder.Property(x => x.ValidFrom).IsRequired();
        builder.Property(x => x.ClosureReason).HasMaxLength(32);
        builder
            .HasIndex(x => new { x.PersonId, x.OrganizationUnitPositionId })
            .HasFilter("[IsDeleted] = 0");
        builder
            .HasIndex(x => x.PersonId)
            .HasDatabaseName("UX_PersonOrganizationalAssignment_OneActivePrimary")
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [IsPrimary] = 1 AND [ValidTo] IS NULL");
        builder.HasIndex(x => new { x.PersonId, x.ValidFrom, x.ValidTo, x.IsPrimary, x.IsDeleted });
        builder.HasIndex(x => new { x.OrganizationUnitPositionId, x.ValidFrom, x.ValidTo, x.IsDeleted });
        builder.HasIndex(x => x.SourceMatrixVersionId);
        builder.HasOne(x => x.ContinuationOfAssignment).WithMany()
            .HasForeignKey(x => x.ContinuationOfAssignmentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.Person)
            .WithMany(x => x.OrganizationalAssignments)
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.OrganizationUnitPosition)
            .WithMany(x => x.PersonOrganizationalAssignments)
            .HasForeignKey(x => x.OrganizationUnitPositionId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.SourceMatrixVersion)
            .WithMany()
            .HasForeignKey(x => x.SourceMatrixVersionId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

