using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileGuildConfiguration : IEntityTypeConfiguration<AgileGuild>
{
    public void Configure(
        EntityTypeBuilder<AgileGuild> builder
    )
    {
        builder.ToTable("AgileGuild");
        builder.HasKey(x => x.Id).HasName("PK_AgileGuild");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.PublicId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.Code).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(180).IsRequired();
        builder.Property(x => x.CommunityLeadDisplayName).HasMaxLength(220);
        builder.Property(x => x.Description).HasMaxLength(1000);
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Activo").IsRequired();
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("UX_AgileGuild_Code");
        builder.HasIndex(x => x.CommunityLeadPersonId)
            .HasDatabaseName("IX_AgileGuild_CommunityLeadPersonId");
        builder.HasOne(x => x.CommunityLeadPerson)
            .WithMany()
            .HasForeignKey(x => x.CommunityLeadPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileGuild_Lead");
    }
}

