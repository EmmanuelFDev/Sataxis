using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class TechnicalPlatformConfiguration : IEntityTypeConfiguration<TechnicalPlatform>
{
    public void Configure(
        EntityTypeBuilder<TechnicalPlatform> builder
    )
    {
        builder.Property(x => x.Criticality).HasMaxLength(32);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Type).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(180);
        builder.ToTable("TechnicalPlatform");
        builder.HasIndex(x => x.Code).IsUnique();
        builder.Property(x => x.CreationPending).HasDefaultValue(false);
        builder.HasOne(x => x.TechnicalOwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.TechnicalOwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_TechnicalPlatform_TechnicalOwnerPerson");
        builder.HasOne(x => x.FunctionalOwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.FunctionalOwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_TechnicalPlatform_FunctionalOwnerPerson");
        builder.HasOne(x => x.SecurityOwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.SecurityOwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_TechnicalPlatform_SecurityOwnerPerson");
    }
}

