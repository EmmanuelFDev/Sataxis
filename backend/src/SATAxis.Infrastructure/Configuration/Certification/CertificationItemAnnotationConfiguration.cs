using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Certification;

public sealed class CertificationItemAnnotationConfiguration : IEntityTypeConfiguration<CertificationItemAnnotation>
{
    public void Configure(
        EntityTypeBuilder<CertificationItemAnnotation> builder
    )
    {
        builder.Property(x => x.Comment).HasMaxLength(4000);
        builder.Property(x => x.FileName).HasMaxLength(255);
        builder.Property(x => x.ContentType).HasMaxLength(150);
        builder.Property(x => x.ContentHash).HasMaxLength(64);
        builder.Property(x => x.FileContent).HasColumnType("varbinary(max)");
        builder.HasIndex(x => new { x.CertificationItemId, x.AnnotationNumber }).IsUnique();
        builder.HasIndex(x => new { x.CertificationItemId, x.CreatedAt });
        builder.HasOne(x => x.CertificationItem)
            .WithMany(x => x.Annotations)
            .HasForeignKey(x => x.CertificationItemId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_CertificationItemAnnotation_CertificationItem");
    }
}
