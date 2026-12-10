using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileTribeConfiguration : IEntityTypeConfiguration<AgileTribe>
{
    public void Configure(
        EntityTypeBuilder<AgileTribe> builder
    )
    {
        builder.ToTable("AgileTribe");
        builder.HasKey(x => x.Id).HasName("PK_AgileTribe");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.PublicId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.Code).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(160).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.TribeOwnerDisplayName).HasMaxLength(220);
        builder.Property(x => x.SponsorOrganizationUnitName).HasMaxLength(220);
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Activo").IsRequired();
        builder.Property(x => x.StartDate).HasColumnType("datetimeoffset");
        builder.Property(x => x.EndDate).HasColumnType("datetimeoffset");
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("UX_AgileTribe_Code");
        builder.HasIndex(x => x.TribeOwnerPersonId).HasDatabaseName("IX_AgileTribe_TribeOwnerPersonId");
        builder.HasIndex(x => x.SponsorOrganizationUnitId).HasDatabaseName("IX_AgileTribe_SponsorOrganizationUnitId");
        builder.HasOne(x => x.TribeOwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.TribeOwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileTribe_Owner");
        builder.HasOne(x => x.SponsorOrganizationUnit)
            .WithMany()
            .HasForeignKey(x => x.SponsorOrganizationUnitId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileTribe_SponsorOrganizationUnit");
    }
}

