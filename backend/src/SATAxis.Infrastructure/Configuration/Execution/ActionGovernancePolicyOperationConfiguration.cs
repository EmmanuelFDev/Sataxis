using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ActionGovernancePolicyOperationConfiguration : IEntityTypeConfiguration<ActionGovernancePolicyOperation>
{
    public void Configure(EntityTypeBuilder<ActionGovernancePolicyOperation> builder)
    {
        builder.ToTable("ActionGovernancePolicyOperation", "sataxis");
        builder.HasKey(x => new { x.PolicyId, x.OperationType });
        builder.Property(x => x.OperationType).HasMaxLength(64);
        builder.Property(x => x.ActiveEntityType).HasMaxLength(128);
        builder.HasQueryFilter(x => !x.Policy.IsDeleted);
        builder.HasIndex(x => new { x.ActiveEntityType, x.OperationType }).IsUnique()
            .HasFilter("[ActiveEntityType] IS NOT NULL");
    }
}
