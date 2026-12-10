using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Sys;

public sealed class SysUserConfiguration : IEntityTypeConfiguration<SysUser>
{
    public void Configure(
        EntityTypeBuilder<SysUser> builder
    )
    {
        builder.ToTable("SysUser");
        builder.Property(x => x.Username).HasMaxLength(256);
        builder.Property(x => x.Email).HasMaxLength(320);
        builder.Property(x => x.DisplayName).HasMaxLength(256);
        builder.Property(x => x.UserType).HasMaxLength(64).HasDefaultValue(SysUserTypes.Internal);
        builder.Property(x => x.AuthenticationSource).HasMaxLength(64).HasDefaultValue(SysAuthenticationSources.Internal);
        builder.Property(x => x.ExternalObjectId).HasMaxLength(256).HasDefaultValue(string.Empty);
        builder.Property(x => x.ExternalDistinguishedName).HasMaxLength(1024).HasDefaultValue(string.Empty);
        builder.Property(x => x.ExternalSecurityIdentifier).HasMaxLength(256).HasDefaultValue(string.Empty);
        builder.Property(x => x.AllowLocalPasswordFallback).HasDefaultValue(false);
        builder.Property(x => x.IsActive).HasDefaultValue(true);
        builder.Property(x => x.MustChangePassword).HasDefaultValue(false);
        builder.Property(x => x.FailedLoginAttempts).HasDefaultValue(0);
        builder.HasIndex(x => x.Email).IsUnique();
        builder.HasIndex(x => x.Username).IsUnique();
        builder.HasIndex(x => x.ExternalObjectId);
        builder.HasIndex(x => x.PersonId)
            .IsUnique()
            .HasFilter("[PersonId] IS NOT NULL AND [IsDeleted] = 0");
        builder.HasOne(x => x.Person)
            .WithMany(x => x.SysUsers)
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_SysUser_Person");
    }
}

