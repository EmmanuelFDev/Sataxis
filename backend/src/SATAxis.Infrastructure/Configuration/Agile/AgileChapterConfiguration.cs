using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileChapterConfiguration : IEntityTypeConfiguration<AgileChapter>
{
    public void Configure(
        EntityTypeBuilder<AgileChapter> builder
    )
    {
        builder.ToTable("AgileChapter");
        builder.HasKey(x => x.Id).HasName("PK_AgileChapter");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.PublicId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.Code).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(180).IsRequired();
        builder.Property(x => x.ChapterLeadDisplayName).HasMaxLength(220);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Activo").IsRequired();
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("UX_AgileChapter_Code");
        builder.HasIndex(x => x.ChapterLeadPersonId)
            .HasDatabaseName("IX_AgileChapter_ChapterLeadPersonId");
        builder.HasOne(x => x.ChapterLeadPerson)
            .WithMany()
            .HasForeignKey(x => x.ChapterLeadPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileChapter_Lead");
    }
}

