using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class BusinessApplicationBusinessProcessConfiguration : IEntityTypeConfiguration<BusinessApplicationBusinessProcess>
{
    public void Configure(EntityTypeBuilder<BusinessApplicationBusinessProcess> builder)
    {
        builder.HasIndex(x => new { x.BusinessApplicationId, x.BusinessProcessId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.BusinessProcessId);
        builder.HasOne(x => x.BusinessApplication)
            .WithMany(x => x.BusinessProcessLinks)
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.BusinessProcess)
            .WithMany(x => x.BusinessApplicationLinks)
            .HasForeignKey(x => x.BusinessProcessId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
