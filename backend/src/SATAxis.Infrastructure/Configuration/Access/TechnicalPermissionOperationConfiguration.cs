using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class TechnicalPermissionOperationConfiguration : IEntityTypeConfiguration<TechnicalPermissionOperation>
{
    public void Configure(
        EntityTypeBuilder<TechnicalPermissionOperation> builder
    )
    {
        builder.Property(x => x.OperationType).HasMaxLength(32);
        builder.Property(x => x.ExecutionMode).HasMaxLength(32);
        builder.Property(x => x.IdempotencyMode).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.HasOne(x => x.TechnicalPermission)
            .WithMany(x => x.Operations)
            .HasForeignKey(x => x.TechnicalPermissionId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(x => new { x.TechnicalPermissionId, x.OperationType })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");
    }
}
