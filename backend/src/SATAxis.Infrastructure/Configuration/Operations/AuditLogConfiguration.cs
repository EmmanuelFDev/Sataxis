using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Operations;

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(
        EntityTypeBuilder<AuditLog> builder
    )
    {
        builder.Property(x => x.TargetEntityType).HasMaxLength(128);
        builder.Property(x => x.Username).HasMaxLength(256);
        builder.Property(x => x.CorrelationId).HasMaxLength(64);
        builder.Property(x => x.Result).HasMaxLength(32);
        builder.Property(x => x.OperationReasonContextJson).HasColumnType("nvarchar(max)");
        builder.Property(x => x.EventCode).HasMaxLength(32).HasDefaultValue(string.Empty);
        builder.Property(x => x.Module).HasMaxLength(64).HasDefaultValue("SYS");
        builder.Property(x => x.Category).HasMaxLength(64).HasDefaultValue("Actividad");
        builder.Property(x => x.Severity).HasMaxLength(8).HasDefaultValue("I");
        builder.Property(x => x.EventType).HasMaxLength(64).HasDefaultValue("Application");
        builder.Property(x => x.Message).HasMaxLength(1024).HasDefaultValue(string.Empty);
        builder.Property(x => x.Source).HasMaxLength(128).HasDefaultValue("SATAxis.Api");
        builder.Property(x => x.RequestPath).HasMaxLength(512).HasDefaultValue(string.Empty);
        builder.Property(x => x.HttpMethod).HasMaxLength(16).HasDefaultValue(string.Empty);
        builder.Property(x => x.ErrorCode).HasMaxLength(32).HasDefaultValue(string.Empty);
        builder.HasIndex(x => x.Timestamp);
        builder.HasIndex(x => new { x.Category, x.Timestamp });
        builder.HasIndex(x => new { x.Module, x.Severity, x.Timestamp });
        builder.HasIndex(x => new { x.Result, x.Timestamp });
        builder.HasIndex(x => new { x.Severity, x.Timestamp });
        builder.HasIndex(x => x.CorrelationId);
        builder.HasIndex(x => x.EventCode);
        builder.HasIndex(x => new { x.Username, x.Timestamp });
    }
}

