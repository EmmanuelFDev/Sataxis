using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileStructureRoleConfigurationConfiguration : IEntityTypeConfiguration<AgileStructureRoleConfiguration>
{
    public void Configure(
        EntityTypeBuilder<AgileStructureRoleConfiguration> builder
    )
    {
        builder.ToTable(
            "AgileStructureRoleConfiguration",
            table => table.HasCheckConstraint(
                "CK_AgileStructureRoleConfiguration_Structure",
                "([StructureType] = N'Tribe' AND [TribeId] IS NOT NULL AND [SquadId] IS NULL AND [ChapterId] IS NULL AND [GuildId] IS NULL) OR " +
                "([StructureType] = N'Squad' AND [TribeId] IS NULL AND [SquadId] IS NOT NULL AND [ChapterId] IS NULL AND [GuildId] IS NULL) OR " +
                "([StructureType] = N'Chapter' AND [TribeId] IS NULL AND [SquadId] IS NULL AND [ChapterId] IS NOT NULL AND [GuildId] IS NULL) OR " +
                "([StructureType] = N'Guild' AND [TribeId] IS NULL AND [SquadId] IS NULL AND [ChapterId] IS NULL AND [GuildId] IS NOT NULL)"));
        builder.HasKey(x => x.Id).HasName("PK_AgileStructureRoleConfiguration");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.PublicId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.StructureType).HasMaxLength(20).IsRequired();
        builder.Property(x => x.StructureId)
            .HasComputedColumnSql("COALESCE([TribeId], [SquadId], [ChapterId], [GuildId])", stored: true);
        builder.Property(x => x.ValidFrom).HasColumnType("datetimeoffset");
        builder.Property(x => x.ValidTo).HasColumnType("datetimeoffset");
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Activo").IsRequired();
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => new { x.StructureType, x.StructureId, x.AgileRoleId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0")
            .HasDatabaseName("UX_AgileStructureRoleConfiguration_Active");
        builder.HasIndex(x => new { x.AgileRoleId, x.IsDeleted, x.Status })
            .HasDatabaseName("IX_AgileStructureRoleConfiguration_Role")
            .IncludeProperties(x => new { x.StructureType, x.StructureId, x.ValidFrom, x.ValidTo, x.ExecutionQueueItemId });
        builder.HasIndex(x => x.ExecutionQueueItemId)
            .HasDatabaseName("IX_AgileStructureRoleConfiguration_ExecutionQueueItemId");
        builder.HasIndex(x => x.ChapterId)
            .HasDatabaseName("IX_AgileStructureRoleConfiguration_ChapterId");
        builder.HasIndex(x => x.GuildId)
            .HasDatabaseName("IX_AgileStructureRoleConfiguration_GuildId");
        builder.HasOne(x => x.AgileRole)
            .WithMany(x => x.StructureConfigurations)
            .HasForeignKey(x => x.AgileRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleConfiguration_AgileRole");
        builder.HasOne(x => x.Tribe)
            .WithMany(x => x.RoleConfigurations)
            .HasForeignKey(x => x.TribeId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleConfiguration_Tribe");
        builder.HasOne(x => x.Squad)
            .WithMany(x => x.RoleConfigurations)
            .HasForeignKey(x => x.SquadId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleConfiguration_Squad");
        builder.HasOne(x => x.Chapter)
            .WithMany(x => x.RoleConfigurations)
            .HasForeignKey(x => x.ChapterId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleConfiguration_Chapter");
        builder.HasOne(x => x.Guild)
            .WithMany(x => x.RoleConfigurations)
            .HasForeignKey(x => x.GuildId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleConfiguration_Guild");
        builder.HasOne(x => x.ExecutionQueueItem)
            .WithMany()
            .HasForeignKey(x => x.ExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileStructureRoleConfiguration_ExecutionQueueItem");
    }
}

