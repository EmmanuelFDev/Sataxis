using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ModelChangeSnapshotConfiguration : IEntityTypeConfiguration<ModelChangeSnapshot>
{
    public void Configure(EntityTypeBuilder<ModelChangeSnapshot> builder)
    {
        builder.ToTable("ModelChangeSnapshot");
        builder.HasKey(x => x.ModelChangeRequestId);
        builder.Property(x => x.ModelChangeRequestId).ValueGeneratedNever();
        builder.Property(x => x.BaseSnapshotHash).HasMaxLength(64);
        builder.Property(x => x.EffectiveSnapshotHash).HasMaxLength(64);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne<ModelChangeRequest>().WithOne(x => x.Snapshot)
            .HasForeignKey<ModelChangeSnapshot>(x => x.ModelChangeRequestId).OnDelete(DeleteBehavior.NoAction);
    }
}
