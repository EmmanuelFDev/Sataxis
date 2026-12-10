using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ApprovalWorkflowConfiguration : IEntityTypeConfiguration<ApprovalWorkflow>
{
    public void Configure(EntityTypeBuilder<ApprovalWorkflow> builder)
    {
        builder.Property(x => x.ResourceType).HasMaxLength(128);
        builder.Property(x => x.SourceType).HasMaxLength(32);
        builder.Property(x => x.OperationType).HasMaxLength(64);
        builder.Property(x => x.ProposalHash).HasMaxLength(64);
        builder.Property(x => x.ReportCycleId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.ReportSnapshotJson).HasColumnType("nvarchar(max)").HasDefaultValue("{}");
        builder.Property(x => x.Title).HasMaxLength(512);
        builder.Property(x => x.Status).HasMaxLength(32);
        builder.HasIndex(x => new { x.SourceType, x.SourceId, x.OperationType, x.IsCurrent }).IsUnique()
            .HasFilter("[IsCurrent] = 1 AND [IsDeleted] = 0");
        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => new { x.ReportCycleId, x.Id });
        builder.HasIndex(x => new { x.CreatedAt, x.Id });
        ApprovalLevelsConfiguration.Configure(builder.Property(x => x.Levels));
        builder.Property(x => x.ResolutionJson).HasColumnType("nvarchar(max)");
    }
}
