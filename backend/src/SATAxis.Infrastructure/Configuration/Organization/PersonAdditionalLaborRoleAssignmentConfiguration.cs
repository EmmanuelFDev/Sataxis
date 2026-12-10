using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class PersonAdditionalLaborRoleAssignmentConfiguration : IEntityTypeConfiguration<PersonAdditionalLaborRoleAssignment>
{
    public void Configure(
        EntityTypeBuilder<PersonAdditionalLaborRoleAssignment> builder
    )
    {
        builder.ToTable("PersonAdditionalLaborRoleAssignment");
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.AssignmentReason).HasMaxLength(1000).HasDefaultValue(string.Empty);
        builder.HasIndex(x => new { x.PersonId, x.LaborRoleId }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.PersonId);
        builder.HasIndex(x => x.LaborRoleId);
        builder.HasIndex(x => x.PersonOrganizationalAssignmentId);
        builder.HasIndex(x => x.SourceMatrixVersionId);
        builder.HasOne(x => x.Person)
            .WithMany(x => x.AdditionalLaborRoleAssignments)
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.LaborRole)
            .WithMany(x => x.AdditionalLaborRoleAssignments)
            .HasForeignKey(x => x.LaborRoleId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.PersonOrganizationalAssignment)
            .WithMany(x => x.AdditionalLaborRoleAssignments)
            .HasForeignKey(x => x.PersonOrganizationalAssignmentId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.SourceMatrixVersion)
            .WithMany()
            .HasForeignKey(x => x.SourceMatrixVersionId)
            .OnDelete(DeleteBehavior.NoAction);
        builder
            .HasIndex(x => new { x.LaborRoleId, x.IsDeleted, x.Status, x.PersonId })
            .HasDatabaseName("IX_PersonAdditionalLaborRoleAssignment_LaborRole_Search")
            .IncludeProperties(x => new { x.ValidFrom, x.ValidTo });
    }
}

