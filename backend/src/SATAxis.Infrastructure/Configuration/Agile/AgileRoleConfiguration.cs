using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileRoleConfiguration : IEntityTypeConfiguration<AgileRole>
{
    public void Configure(
        EntityTypeBuilder<AgileRole> builder
    )
    {
        builder.ToTable("AgileRole");
        builder.HasKey(x => x.Id).HasName("PK_AgileRole");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.PublicId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.Code).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(180).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Activo").IsRequired();
        builder.Property(x => x.ValidFrom).HasColumnType("datetimeoffset");
        builder.Property(x => x.ValidTo).HasColumnType("datetimeoffset");
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("UX_AgileRole_Code");
    }
}

