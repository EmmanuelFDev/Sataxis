using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileTribeBusinessProcessConfiguration : IEntityTypeConfiguration<AgileTribeBusinessProcess>
{
    public void Configure(EntityTypeBuilder<AgileTribeBusinessProcess> builder)
    {
        builder.HasIndex(x => new { x.AgileTribeId, x.BusinessProcessId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.BusinessProcessId);
        builder.HasOne(x => x.AgileTribe)
            .WithMany(x => x.BusinessProcessLinks)
            .HasForeignKey(x => x.AgileTribeId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.BusinessProcess)
            .WithMany(x => x.AgileTribeLinks)
            .HasForeignKey(x => x.BusinessProcessId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
