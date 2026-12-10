using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Risk;

public sealed class SoDViolationConfiguration : IEntityTypeConfiguration<SoDViolation>
{
    public void Configure(
        EntityTypeBuilder<SoDViolation> builder
    )
    {
        builder.Property(x => x.Severity).HasMaxLength(32);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasOne(x => x.SoDRule)
            .WithMany()
            .HasForeignKey(x => x.SoDRuleId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDViolation_SoDRule");
        builder.HasIndex(x => x.SoDRuleId);

        builder.HasOne(x => x.Person)
            .WithMany()
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDViolation_Person");
        builder.HasIndex(x => x.PersonId);
        builder.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDViolation_Account");
        builder.HasIndex(x => x.AccountId);
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDViolation_TechnicalPlatform");
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDViolation_BusinessApplication");
        builder.HasIndex(x => x.BusinessApplicationId);
        builder.HasOne(x => x.AccessDeviation)
            .WithMany(x => x.SoDViolations)
            .HasForeignKey(x => x.AccessDeviationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SoDViolation_AccessDeviation");
        builder.HasIndex(x => x.AccessDeviationId);
    }
}

