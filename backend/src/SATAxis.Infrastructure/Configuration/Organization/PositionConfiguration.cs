using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class PositionConfiguration : IEntityTypeConfiguration<Position>
{
    public void Configure(
        EntityTypeBuilder<Position> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Criticality).HasMaxLength(32);
        builder.Property(x => x.Code).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(180);
        builder.HasOne(position => position.ResponsiblePerson)
            .WithMany()
            .HasForeignKey(position => position.ResponsiblePersonId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

