using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixTemplateFieldConfiguration : IEntityTypeConfiguration<MatrixTemplateField>
{
    public void Configure(
        EntityTypeBuilder<MatrixTemplateField> builder
    )
    {
        builder.Property(x => x.FieldType).HasMaxLength(80);
        builder.Property(x => x.DisplayName).HasMaxLength(200);
        builder.HasIndex(x => new { x.MatrixTemplateId, x.InternalName })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");

        builder.HasOne(x => x.MatrixTemplate)
            .WithMany(x => x.Fields)
            .HasForeignKey(x => x.MatrixTemplateId)
            .OnDelete(DeleteBehavior.NoAction)
            .IsRequired()
            .HasConstraintName("FK_MatrixTemplateField_MatrixTemplate_MatrixTemplateId");
    }
}

