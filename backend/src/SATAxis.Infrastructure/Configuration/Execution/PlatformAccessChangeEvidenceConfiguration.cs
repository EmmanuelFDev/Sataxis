using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class PlatformAccessChangeEvidenceConfiguration : IEntityTypeConfiguration<PlatformAccessChangeEvidence>
{
    public void Configure(
        EntityTypeBuilder<PlatformAccessChangeEvidence> builder
    )
    {
        builder.ToTable("PlatformAccessChangeEvidence");
        builder.HasKey(x => x.Id).HasName("PK_PlatformAccessChangeEvidence");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.Operation).HasMaxLength(32).IsRequired();
        builder.Property(x => x.PlatformType).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Target).HasMaxLength(1000).HasDefaultValue(string.Empty).IsRequired();
        builder.Property(x => x.CommandHash).HasMaxLength(128).HasDefaultValue(string.Empty).IsRequired();
        builder.Property(x => x.RequestJson).HasColumnType("nvarchar(max)").HasDefaultValue("{}").IsRequired();
        builder.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").HasDefaultValue("{}").IsRequired();
        builder.Property(x => x.VerificationJson).HasColumnType("nvarchar(max)").HasDefaultValue("{}").IsRequired();
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Pending").IsRequired();
        builder.Property(x => x.StartedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.Error).HasColumnType("nvarchar(max)").HasDefaultValue(string.Empty).IsRequired();
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSUTCDATETIME()");
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.AccessRemediationTaskId);
        builder.HasIndex(x => x.ConnectorId);
        builder.HasIndex(x => x.PersonId);
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.TechnicalRoleId);
        builder.HasIndex(x => x.TechnicalPermissionId);
        builder.HasIndex(x => new { x.ExecutionQueueItemId, x.StartedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_PlatformAccessChangeEvidence_ExecutionQueueItem")
            .IncludeProperties(x => new { x.Status, x.ConnectorId, x.PersonId, x.AccountId, x.Operation, x.PlatformType });
        builder.HasOne(x => x.ExecutionQueueItem)
            .WithMany()
            .HasForeignKey(x => x.ExecutionQueueItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PlatformAccessChangeEvidence_ExecutionQueueItem");
        builder.HasOne(x => x.AccessRemediationTask)
            .WithMany()
            .HasForeignKey(x => x.AccessRemediationTaskId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PlatformAccessChangeEvidence_AccessRemediationTask");
        builder.HasOne(x => x.Connector)
            .WithMany()
            .HasForeignKey(x => x.ConnectorId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PlatformAccessChangeEvidence_Connector");
        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PlatformAccessChangeEvidence_Person");
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PlatformAccessChangeEvidence_Account");
        builder.HasOne(x => x.TechnicalRole)
            .WithMany()
            .HasForeignKey(x => x.TechnicalRoleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PlatformAccessChangeEvidence_TechnicalRole");
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_PlatformAccessChangeEvidence_TechnicalPermission");
    }
}

