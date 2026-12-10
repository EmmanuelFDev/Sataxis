using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration;

internal sealed class PersonAccessExclusionConfiguration : IEntityTypeConfiguration<PersonAccessExclusion>
{
    public void Configure(EntityTypeBuilder<PersonAccessExclusion> builder)
    {
        builder.Property(x => x.Reason).HasMaxLength(2000).IsRequired();
        builder.Property(x => x.RemovalReason).HasMaxLength(2000);
        builder.ToTable(t =>
        {
            const string structures = "(IIF([TribeId] IS NULL,0,1)+IIF([SquadId] IS NULL,0,1)+IIF([ChapterId] IS NULL,0,1)+IIF([GuildId] IS NULL,0,1))";
            t.HasCheckConstraint("CK_PersonAccessExclusion_Context",
                $"([OrganizationUnitId] IS NOT NULL AND [PositionId] IS NOT NULL AND [AgileRoleId] IS NULL AND [PendingAgileAssignmentId] IS NULL AND {structures}=0) OR " +
                $"([OrganizationUnitId] IS NULL AND [PositionId] IS NULL AND [AgileRoleId] IS NOT NULL AND [PendingPositionAssignmentId] IS NULL AND [LaborRoleId] IS NULL AND {structures}=1)");
            t.HasCheckConstraint("CK_PersonAccessExclusion_Target",
                "IIF([LaborRoleId] IS NULL,0,1)+IIF([TechnicalRoleId] IS NULL,0,1)+IIF([TechnicalPermissionId] IS NULL,0,1)=1");
            t.HasCheckConstraint("CK_PersonAccessExclusion_Withdrawal",
                "[WithdrawsId] IS NULL OR [PendingPositionAssignmentId] IS NOT NULL OR [PendingAgileAssignmentId] IS NOT NULL");
        });
        builder.HasIndex(x => new { x.PersonId, x.OrganizationUnitId, x.PositionId, x.AgileRoleId,
            x.TribeId, x.SquadId, x.ChapterId, x.GuildId, x.LaborRoleId, x.TechnicalRoleId, x.TechnicalPermissionId,
            x.PendingPositionAssignmentId, x.PendingAgileAssignmentId })
            .HasDatabaseName("UX_PersonAccessExclusion_ContextTarget").IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.AgileRoleId, x.SquadId, x.TribeId, x.ChapterId, x.GuildId, x.PersonId });
        builder.HasIndex(x => new { x.PositionId, x.OrganizationUnitId, x.PersonId });
        builder.HasOne<Person>().WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<OrganizationUnit>().WithMany().HasForeignKey(x => x.OrganizationUnitId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Position>().WithMany().HasForeignKey(x => x.PositionId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AgileRole>().WithMany().HasForeignKey(x => x.AgileRoleId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AgileTribe>().WithMany().HasForeignKey(x => x.TribeId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AgileSquad>().WithMany().HasForeignKey(x => x.SquadId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AgileChapter>().WithMany().HasForeignKey(x => x.ChapterId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AgileGuild>().WithMany().HasForeignKey(x => x.GuildId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<LaborRole>().WithMany().HasForeignKey(x => x.LaborRoleId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TechnicalRole>().WithMany().HasForeignKey(x => x.TechnicalRoleId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<TechnicalPermission>().WithMany().HasForeignKey(x => x.TechnicalPermissionId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PersonOrganizationalAssignment>().WithMany().HasForeignKey(x => x.PendingPositionAssignmentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PersonAgileRoleAssignment>().WithMany().HasForeignKey(x => x.PendingAgileAssignmentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<PersonAccessExclusion>().WithMany().HasForeignKey(x => x.WithdrawsId).OnDelete(DeleteBehavior.NoAction);
    }
}
