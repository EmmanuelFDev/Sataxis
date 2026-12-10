using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Execution;

public sealed class ScheduledJobConfiguration : IEntityTypeConfiguration<ScheduledJob>
{
    public void Configure(
        EntityTypeBuilder<ScheduledJob> builder
    )
    {
        builder.Property(x => x.JobType).HasMaxLength(128);
        builder.Property(x => x.ScheduleType).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Name).HasMaxLength(256);
        builder.HasIndex(x => x.Code)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
        // Las etiquetas operativas de la cola deben tener longitudes acotadas.
        // Sin esta configuración, EnsureCreated materializa Priority como
        // nvarchar(max) y un índice posterior puede fallar con SQL Server 1919.
    }
}

