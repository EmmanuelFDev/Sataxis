using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class PersonAgileRoleAssignmentConfiguration : IEntityTypeConfiguration<PersonAgileRoleAssignment>
{
    public void Configure(
        EntityTypeBuilder<PersonAgileRoleAssignment> builder
    )
    {
        builder.ToTable(
            "PersonAgileRoleAssignment",
            table =>
            {
                table.HasCheckConstraint(
                    "CK_PersonAgileRoleAssignment_Structure",
                    "([StructureType] = N'Tribe' AND [TribeId] IS NOT NULL AND [SquadId] IS NULL AND [ChapterId] IS NULL AND [GuildId] IS NULL) OR " +
                    "([StructureType] = N'Squad' AND [TribeId] IS NULL AND [SquadId] IS NOT NULL AND [ChapterId] IS NULL AND [GuildId] IS NULL) OR " +
                    "([StructureType] = N'Chapter' AND [TribeId] IS NULL AND [SquadId] IS NULL AND [ChapterId] IS NOT NULL AND [GuildId] IS NULL) OR " +
                    "([StructureType] = N'Guild' AND [TribeId] IS NULL AND [SquadId] IS NULL AND [ChapterId] IS NULL AND [GuildId] IS NOT NULL)");
                table.HasCheckConstraint(
                    "CK_PersonAgileRoleAssignment_RemovalLifecycle",
                    "([RemovalCompletedAt] IS NULL OR ([RemovalRequestedAt] IS NOT NULL AND [RemovalFailedAt] IS NULL)) AND " +
                    "([RemovalFailedAt] IS NULL OR ([RemovalRequestedAt] IS NOT NULL AND [RemovalCompletedAt] IS NULL))");
            });
        builder.HasKey(x => x.Id).HasName("PK_PersonAgileRoleAssignment");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.PublicId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.EmployeeNumber).HasMaxLength(80);
        builder.Property(x => x.PersonDisplayName).HasMaxLength(220);
        builder.Property(x => x.TribeCode).HasMaxLength(64);
        builder.Property(x => x.TribeName).HasMaxLength(180);
        builder.Property(x => x.SquadCode).HasMaxLength(64);
        builder.Property(x => x.SquadName).HasMaxLength(180);
        builder.Property(x => x.ChapterCode).HasMaxLength(64);
        builder.Property(x => x.ChapterName).HasMaxLength(180);
        builder.Property(x => x.GuildCode).HasMaxLength(64);
        builder.Property(x => x.GuildName).HasMaxLength(180);
        builder.Property(x => x.AgileRoleCode).HasMaxLength(64);
        builder.Property(x => x.AgileRoleName).HasMaxLength(180);
        builder.Property(x => x.StartDate).HasColumnType("datetimeoffset");
        builder.Property(x => x.EndDate).HasColumnType("datetimeoffset");
        builder.Property(x => x.RemovalReason).HasMaxLength(4000);
        builder.Property(x => x.RemovalFailure).HasMaxLength(2000);
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Activo").IsRequired();
        builder.Property(x => x.StructureType).HasMaxLength(20).IsRequired();
        builder.Property(x => x.AssignmentMode).HasMaxLength(32).HasDefaultValue("Permanente").IsRequired();
        builder.Property(x => x.DerivedTechnicalPermissionCount).HasDefaultValue(0);
        builder.Property(x => x.ExpectedTechnicalPermissionCount).HasDefaultValue(0);
        builder.Property(x => x.UnexpectedTechnicalPermissionCount).HasDefaultValue(0);
        builder.Property(x => x.SoDConflictCount).HasDefaultValue(0);
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => new { x.PersonId, x.IsDeleted, x.Status })
            .HasDatabaseName("IX_PersonAgileRoleAssignment_Person")
            .IncludeProperties(x => new { x.TribeId, x.SquadId, x.ChapterId, x.GuildId, x.AgileRoleId, x.StartDate, x.EndDate });
        builder.HasIndex(x => new { x.AgileRoleId, x.IsDeleted, x.Status })
            .HasDatabaseName("IX_PersonAgileRoleAssignment_Role")
            .IncludeProperties(x => new { x.PersonId, x.TribeId, x.SquadId, x.ChapterId, x.GuildId });
        builder.HasIndex(x => x.ExecutionQueueItemId)
            .HasDatabaseName("IX_PersonAgileRoleAssignment_ExecutionQueueItemId");
        builder.HasIndex(x => x.RequestedBySysUserId)
            .HasDatabaseName("IX_PersonAgileRoleAssignment_RequestedBySysUserId");
        builder.HasIndex(x => x.ChapterId)
            .HasDatabaseName("IX_PersonAgileRoleAssignment_ChapterId");
        builder.HasIndex(x => x.GuildId)
            .HasDatabaseName("IX_PersonAgileRoleAssignment_GuildId");
        builder.HasIndex(x => new { x.PersonId, x.TribeId, x.AgileRoleId, x.StartDate, x.EndDate })
            .HasFilter("[IsDeleted] = 0 AND [Status] <> N'Removido' AND [Status] <> N'Removed' AND [TribeId] IS NOT NULL")
            .HasDatabaseName("IX_PersonAgileRoleAssignment_PersonTribeRole");
        builder.HasIndex(x => new { x.PersonId, x.SquadId, x.AgileRoleId, x.StartDate, x.EndDate })
            .HasFilter("[IsDeleted] = 0 AND [Status] <> N'Removido' AND [Status] <> N'Removed' AND [SquadId] IS NOT NULL")
            .HasDatabaseName("IX_PersonAgileRoleAssignment_PersonSquadRole");
        builder.HasIndex(x => new { x.PersonId, x.ChapterId, x.AgileRoleId, x.StartDate, x.EndDate })
            .HasFilter("[IsDeleted] = 0 AND [Status] <> N'Removido' AND [Status] <> N'Removed' AND [ChapterId] IS NOT NULL")
            .HasDatabaseName("IX_PersonAgileRoleAssignment_PersonChapterRole");
        builder.HasIndex(x => new { x.PersonId, x.GuildId, x.AgileRoleId, x.StartDate, x.EndDate })
            .HasFilter("[IsDeleted] = 0 AND [Status] <> N'Removido' AND [Status] <> N'Removed' AND [GuildId] IS NOT NULL")
            .HasDatabaseName("IX_PersonAgileRoleAssignment_PersonGuildRole");
        builder.HasOne(x => x.Person)
            .WithMany(x => x.AgileRoleAssignments)
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PersonAgileRoleAssignment_Person");
        builder.HasOne(x => x.AgileRole)
            .WithMany(x => x.PersonAssignments)
            .HasForeignKey(x => x.AgileRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PersonAgileRoleAssignment_AgileRole");
        builder.HasOne(x => x.Tribe)
            .WithMany(x => x.PersonRoleAssignments)
            .HasForeignKey(x => x.TribeId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PersonAgileRoleAssignment_Tribe");
        builder.HasOne(x => x.Squad)
            .WithMany(x => x.PersonRoleAssignments)
            .HasForeignKey(x => x.SquadId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PersonAgileRoleAssignment_Squad");
        builder.HasOne(x => x.Chapter)
            .WithMany(x => x.PersonRoleAssignments)
            .HasForeignKey(x => x.ChapterId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PersonAgileRoleAssignment_Chapter");
        builder.HasOne(x => x.Guild)
            .WithMany(x => x.PersonRoleAssignments)
            .HasForeignKey(x => x.GuildId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PersonAgileRoleAssignment_Guild");
        builder.HasOne(x => x.ExecutionQueueItem)
            .WithMany()
            .HasForeignKey(x => x.ExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PersonAgileRoleAssignment_ExecutionQueueItem");
        builder.HasOne(x => x.RequestedBySysUser)
            .WithMany()
            .HasForeignKey(x => x.RequestedBySysUserId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PersonAgileRoleAssignment_RequestedBySysUser");
    }
}

