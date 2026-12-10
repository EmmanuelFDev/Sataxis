using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ApprovalWorkflowDecisionConfiguration : IEntityTypeConfiguration<ApprovalWorkflowDecision>
{
    public void Configure(EntityTypeBuilder<ApprovalWorkflowDecision> builder)
    {
        builder.Property(x => x.Username).HasMaxLength(256);
        builder.Property(x => x.UserDisplayName).HasMaxLength(256).HasDefaultValue("");
        builder.Property(x => x.UserEmail).HasMaxLength(320).HasDefaultValue("");
        builder.Property(x => x.Decision).HasMaxLength(16);
        builder.Property(x => x.Comment).HasMaxLength(2000);
        // Las lecturas de historial reúnen votos con y sin obligación. Los
        // índices únicos filtrados no cubren esa búsqueda completa por flujo.
        builder.HasIndex(x => x.ApprovalWorkflowId);
        builder.HasIndex(x => new { x.ApprovalWorkflowId, x.Level }).IsUnique().HasFilter("[ObligationId] IS NULL");
        builder.HasIndex(x => new { x.ApprovalWorkflowId, x.ObligationId }).IsUnique().HasFilter("[ObligationId] IS NOT NULL");
        builder.HasIndex(x => new { x.ApprovalWorkflowId, x.SysUserId }).IsUnique().HasFilter("[ObligationId] IS NULL");
        builder.HasIndex(x => new { x.DecidedAt, x.ApprovalWorkflowId });
        builder.HasOne<ApprovalWorkflow>().WithMany().HasForeignKey(x => x.ApprovalWorkflowId).OnDelete(DeleteBehavior.NoAction);
    }
}
