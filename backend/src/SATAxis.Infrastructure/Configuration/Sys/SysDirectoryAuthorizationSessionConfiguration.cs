using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Sys;

public sealed class SysDirectoryAuthorizationSessionConfiguration : IEntityTypeConfiguration<SysDirectoryAuthorizationSession>
{
    public void Configure(EntityTypeBuilder<SysDirectoryAuthorizationSession> builder)
    {
        builder.Property(session => session.Id).ValueGeneratedNever();
        builder.Property(session => session.DirectoryRevision).HasMaxLength(128);
        builder.Property(session => session.DirectoryIdentity).HasMaxLength(64).IsUnicode(false);
        builder.HasIndex(session => new { session.SysUserId, session.VerifiedAt });
        builder.HasIndex(session => session.ExpiresAt);
        builder.HasOne<SysUser>().WithMany().HasForeignKey(session => session.SysUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
