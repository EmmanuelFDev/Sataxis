using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class TechnicalAccessResourceConfiguration : IEntityTypeConfiguration<TechnicalAccessResource>
{
    public void Configure(
        EntityTypeBuilder<TechnicalAccessResource> builder
    )
    {
        builder.ToTable("TechnicalAccessResource", table => table.HasCheckConstraint(
            "CK_TechnicalAccessResource_ResourceType",
            "[ResourceType] COLLATE Latin1_General_100_BIN2 IN (N'Function', N'Screen', N'Transaction', N'Menu', N'Folder', N'License', N'Object', N'PlatformRole', N'ActiveDirectoryGroup')"));
        builder.HasIndex(x => x.BusinessApplicationId)
            .HasDatabaseName("IX_TechnicalAccessResource_BusinessApplicationId");
        builder.HasIndex(x => x.ParentTechnicalAccessResourceId)
            .HasDatabaseName("IX_TechnicalAccessResource_ParentTechnicalAccessResourceId");
        builder.HasIndex(x => new { x.TechnicalConnectionId, x.BusinessApplicationId, x.Code }).IsUnique();
        builder.Property(x => x.ResourceType).HasMaxLength(64);
        builder.Property(x => x.ExternalReference).HasMaxLength(512);
        builder.Property(x => x.ExternalReferenceType).HasMaxLength(64);
        builder.Property(x => x.ExternalScope).HasMaxLength(256);
        builder.Property(x => x.ResourcePath).HasMaxLength(2048);
        builder.Property(x => x.ResolvedExternalReference).HasMaxLength(512);
        builder.Property(x => x.ResolvedExternalReferenceType).HasMaxLength(64);
        builder.Property(x => x.ResolvedResourcePath).HasMaxLength(2048);
        builder.HasIndex(x => new
            {
                x.TechnicalConnectionId,
                x.ExternalScope,
                x.ExternalReferenceType,
                x.ExternalReference
            })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [ExternalReference] <> N''");
        builder.HasIndex(x => new
            {
                x.TechnicalConnectionId,
                x.ResolvedExternalReferenceType,
                x.ResolvedExternalReference
            })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [ResolvedExternalReference] <> N''");
        builder.HasOne(x => x.TechnicalConnection)
            .WithMany(x => x.TechnicalAccessResources)
            .HasForeignKey(x => x.TechnicalConnectionId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_TechnicalAccessResource_TechnicalConnection");
        builder.HasOne(x => x.BusinessApplication)
            .WithMany(x => x.TechnicalAccessResources)
            .HasForeignKey(x => x.BusinessApplicationId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_TechnicalAccessResource_BusinessApplication");
        builder.HasOne(x => x.ParentTechnicalAccessResource)
            .WithMany(x => x.ChildTechnicalAccessResources)
            .HasForeignKey(x => x.ParentTechnicalAccessResourceId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_TechnicalAccessResource_ParentTechnicalAccessResource");
    }
}

