using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Configuration.Access;

public sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(
        EntityTypeBuilder<Account> builder
    )
    {
        builder.Property(x => x.AccountType).HasMaxLength(64);
        builder.Property(x => x.Status).HasMaxLength(64);
        builder.Property(x => x.Username).HasMaxLength(450);
        builder.Property(x => x.NormalizedUsername).HasMaxLength(450);
        builder.Property(x => x.IsMainAccount).HasDefaultValue(false);
        builder.Property(x => x.IdentityRevision).HasDefaultValueSql("NEWID()");
        builder.HasIndex(x => x.PersonId)
            .HasDatabaseName("IX_Account_PersonId");
        builder.HasIndex(x => x.PersonId, "UX_Account_MainPerson")
            .IsUnique().HasFilter("[IsDeleted] = 0 AND [IsMainAccount] = 1 AND [PersonId] IS NOT NULL");
        builder.ToTable(table => table.HasCheckConstraint("CK_Account_MainPerson",
            "[IsMainAccount] = 0 OR ([PersonId] IS NOT NULL AND [AccountType] = N'Named')"));
        builder.HasIndex(x => x.TechnicalPlatformId)
            .HasDatabaseName("IX_Account_TechnicalPlatformId");
        builder
            .HasIndex(x => new { x.PersonId, x.TechnicalPlatformId, x.NormalizedUsername })
            .HasDatabaseName("IX_Account_PossibleDuplicate")
            .HasFilter("[IsDeleted] = 0");
        builder
            .HasIndex(x => new { x.PersonId, x.IsDeleted, x.Status })
            .HasDatabaseName("IX_Account_Person_Search")
            .IncludeProperties(x => new { x.Id, x.TechnicalPlatformId, x.IsPrivileged });
        builder.HasOne(x => x.Person)
            .WithMany(x => x.Accounts)
            .HasForeignKey(x => x.PersonId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Account_Person");
        builder.HasOne(x => x.TechnicalPlatform)
            .WithMany(x => x.Accounts)
            .HasForeignKey(x => x.TechnicalPlatformId)
            .OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("FK_Account_TechnicalPlatform");
    }
}

