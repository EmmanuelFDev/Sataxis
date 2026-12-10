using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Matrix;

public sealed class MatrixTemplateConfiguration : IEntityTypeConfiguration<MatrixTemplate>
{
    public void Configure(
        EntityTypeBuilder<MatrixTemplate> builder
    )
    {
        builder.Property(x => x.MatrixType).HasMaxLength(80);
        builder.Property(x => x.Name).HasMaxLength(200);
        builder.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.TechnicalPlatformId);
        builder.HasIndex(x => x.BusinessApplicationId);

        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany()
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixTemplate_TechnicalPlatform_TechnicalPlatformId");

        builder.HasOne(x => x.BusinessApplication)
            .WithMany()
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_MatrixTemplate_BusinessApplication_BusinessApplicationId");
    }
}

