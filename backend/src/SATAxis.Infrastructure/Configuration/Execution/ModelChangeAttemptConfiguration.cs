using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ModelChangeAttemptConfiguration : IEntityTypeConfiguration<ModelChangeAttempt>
{
    public void Configure(EntityTypeBuilder<ModelChangeAttempt> builder)
    {
        builder.ToTable("ModelChangeAttempt", table =>
        {
            table.HasCheckConstraint("CK_ModelChangeAttempt_Executor", "[Executor] IN ('Api','Worker') AND [Number] > 0");
            table.HasCheckConstraint("CK_ModelChangeAttempt_Result",
                "([FinishedAt] IS NULL AND [Result] IS NULL AND [FailureCode] IS NULL) OR " +
                "([FinishedAt] IS NOT NULL AND [FinishedAt] >= [StartedAt] AND [Result] IS NOT NULL AND " +
                "(([Result] = 'Applied' AND [FailureCode] IS NULL) OR ([Result] = 'Failed' AND [FailureCode] IS NOT NULL)))");
        });
        builder.HasKey(x => new { x.ModelChangeRequestId, x.Number });
        builder.Property(x => x.Executor).HasMaxLength(16);
        builder.Property(x => x.Result).HasMaxLength(32);
        builder.Property(x => x.FailureCode).HasMaxLength(128);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.ModelChangeRequestId, "UX_ModelChangeAttempt_Active")
            .IsUnique().HasFilter("[FinishedAt] IS NULL");
        builder.HasIndex(x => x.ModelChangeRequestId, "UX_ModelChangeAttempt_Applied")
            .IsUnique().HasFilter("[Result] = 'Applied'");
        builder.HasOne<ModelChangeRequest>().WithMany().HasForeignKey(x => x.ModelChangeRequestId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<SysUser>().WithMany().HasForeignKey(x => x.ActorSysUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
