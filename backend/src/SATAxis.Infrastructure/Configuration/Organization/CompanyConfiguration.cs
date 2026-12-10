using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Organization;

public sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(
        EntityTypeBuilder<Company> builder
    )
    {
        builder.Property(x => x.Name).HasMaxLength(150);
        builder.Property(x => x.LegalName).HasMaxLength(200);
        builder.HasIndex(x => x.Code).IsUnique();
        builder.Property(x => x.CreationPending).HasDefaultValue(false);
    }
}

