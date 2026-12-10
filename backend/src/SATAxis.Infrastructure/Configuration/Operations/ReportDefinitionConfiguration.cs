using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class ReportDefinitionConfiguration : IEntityTypeConfiguration<ReportDefinition>
{
    public void Configure(
        EntityTypeBuilder<ReportDefinition> builder
    )
    {
        builder.Property(x => x.QueryType).HasMaxLength(128);
        builder.Property(x => x.Name).HasMaxLength(256);
        builder.HasIndex(x => x.Code).IsUnique();
    }
}

