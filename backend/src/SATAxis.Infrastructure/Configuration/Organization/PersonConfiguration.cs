using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class PersonConfiguration : IEntityTypeConfiguration<Person>
{
    public void Configure(
        EntityTypeBuilder<Person> builder
    )
    {
        builder.Property(x => x.Email).HasMaxLength(320);
        builder.Property(x => x.EmploymentType).HasMaxLength(64);
        builder.Property(x => x.FirstName).HasMaxLength(256);
        builder.Property(x => x.AccountNameInputRevisionsJson).HasMaxLength(4000).HasDefaultValue("{}");
        builder.Property(x => x.LastName).HasMaxLength(256);
        builder.Property(x => x.EmploymentStatus).HasMaxLength(64);
        builder.HasIndex(x => x.EmployeeNumber).IsUnique();
        builder.HasIndex(x => x.CompanyId);
        builder.HasIndex(x => x.CostCenterId);
        builder.HasOne(x => x.Company)
            .WithMany(x => x.Persons)
            .HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(x => x.CostCenter)
            .WithMany(x => x.Persons)
            .HasForeignKey(x => x.CostCenterId)
            .OnDelete(DeleteBehavior.NoAction);
        builder
            .HasIndex(x => new { x.IsDeleted, x.EmploymentStatus, x.LastName, x.FirstName })
            .HasDatabaseName("IX_Person_Search");
    }
}

