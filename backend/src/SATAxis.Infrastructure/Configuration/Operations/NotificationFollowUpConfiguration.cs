using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class NotificationFollowUpConfiguration : IEntityTypeConfiguration<NotificationFollowUp>
{
    public void Configure(EntityTypeBuilder<NotificationFollowUp> builder)
    {
        builder.ToTable("NotificationFollowUp", "sataxis");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EvidenceKey).HasMaxLength(400);
        builder.Property(x => x.State).HasMaxLength(32);
        builder.HasIndex(x => new { x.NotificationOccurrenceId, x.EvidenceKey }).IsUnique();
        builder.HasOne(x => x.Occurrence).WithMany().HasForeignKey(x => x.NotificationOccurrenceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(x => !x.Occurrence.IsDeleted);
    }
}
