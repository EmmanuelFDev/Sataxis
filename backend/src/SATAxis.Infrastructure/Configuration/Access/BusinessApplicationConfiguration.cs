using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class BusinessApplicationConfiguration : IEntityTypeConfiguration<BusinessApplication>
{
    public void Configure(
        EntityTypeBuilder<BusinessApplication> builder
    )
    {
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Criticality).HasMaxLength(32);
        builder.Property(x => x.Name).HasMaxLength(180);
        builder.ToTable("BusinessApplication");
        builder.Property(x => x.CreationPending).HasDefaultValue(false);
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasOne(x => x.FunctionalOwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.FunctionalOwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_BusinessApplication_FunctionalOwnerPerson");
        builder.HasOne(x => x.TechnicalOwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.TechnicalOwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_BusinessApplication_TechnicalOwnerPerson");
    }
}

