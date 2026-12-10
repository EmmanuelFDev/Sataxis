using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Agile;

public sealed class AgileSquadConfiguration : IEntityTypeConfiguration<AgileSquad>
{
    public void Configure(
        EntityTypeBuilder<AgileSquad> builder
    )
    {
        builder.ToTable("AgileSquad");
        builder.HasKey(x => x.Id).HasName("PK_AgileSquad");
        builder.Property(x => x.Id).ValueGeneratedOnAdd();
        builder.Property(x => x.PublicId).HasDefaultValueSql("NEWID()");
        builder.Property(x => x.Code).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(180).IsRequired();
        builder.Property(x => x.TribeCode).HasMaxLength(64);
        builder.Property(x => x.TribeName).HasMaxLength(180);
        builder.Property(x => x.ProductOwnerDisplayName).HasMaxLength(220);
        builder.Property(x => x.TechnicalLeadDisplayName).HasMaxLength(220);
        builder.Property(x => x.FunctionalOwnerDisplayName).HasMaxLength(220);
        builder.Property(x => x.Objective).HasMaxLength(1200);
        builder.Property(x => x.Status).HasMaxLength(32).HasDefaultValue("Activo").IsRequired();
        builder.Property(x => x.StartDate).HasColumnType("datetimeoffset");
        builder.Property(x => x.EndDate).HasColumnType("datetimeoffset");
        builder.Property(x => x.IsDeleted).HasDefaultValue(false);
        builder.Property(x => x.CreatedAt).HasDefaultValueSql("SYSDATETIMEOFFSET()");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.Code).IsUnique().HasDatabaseName("UX_AgileSquad_Code");
        builder.HasIndex(x => x.TribeId).HasDatabaseName("IX_AgileSquad_TribeId");
        builder.HasIndex(x => x.ProductOwnerPersonId).HasDatabaseName("IX_AgileSquad_ProductOwnerPersonId");
        builder.HasIndex(x => x.TechnicalLeadPersonId).HasDatabaseName("IX_AgileSquad_TechnicalLeadPersonId");
        builder.HasIndex(x => x.FunctionalOwnerPersonId).HasDatabaseName("IX_AgileSquad_FunctionalOwnerPersonId");
        builder.HasOne(x => x.Tribe)
            .WithMany(x => x.Squads)
            .HasForeignKey(x => x.TribeId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileSquad_Tribe");
        builder.HasOne(x => x.ProductOwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.ProductOwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileSquad_ProductOwner");
        builder.HasOne(x => x.TechnicalLeadPerson)
            .WithMany()
            .HasForeignKey(x => x.TechnicalLeadPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileSquad_TechnicalLead");
        builder.HasOne(x => x.FunctionalOwnerPerson)
            .WithMany()
            .HasForeignKey(x => x.FunctionalOwnerPersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_AgileSquad_FunctionalOwner");
    }
}

