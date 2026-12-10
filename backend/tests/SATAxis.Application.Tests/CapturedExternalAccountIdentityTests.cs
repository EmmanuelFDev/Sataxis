using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class CapturedExternalAccountIdentityTests
{
    [Fact]
    public async Task ActiveDirectoryCaptureVerifiesPendingManualIdentityAndKeepsTheSameObjectAfterRename()
    {
        await using var db = CreateDatabase();
        Seed(db);
        await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = await db.Accounts.SingleAsync();
        var service = new AccessImpactService(db, new NoOpAuditWriter(), null!, null!);

        Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 10,
            "S-1-5-21-100", "GUID-100", "original", "Active", "CN=original", false, default));
        Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 11,
            "S-1-5-21-100", "GUID-100", "renombrada", "Active", "CN=renombrada", false, default));

        db.ChangeTracker.Clear();
        var relation = await db.AccountTechnicalConnections.AsNoTracking().SingleAsync();
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, relation.ResolutionStatus);
        Assert.Equal("S-1-5-21-100", relation.ExternalAccountId);
        Assert.Equal("renombrada", relation.ObservedAccountName);
        Assert.Equal("Manual", relation.Source);
        Assert.Contains("\"connectorRunId\":11", relation.ResolutionEvidenceJson);
        Assert.DoesNotContain("maintenanceHistory", relation.ResolutionEvidenceJson);
    }

    [Fact]
    public async Task AdditionalApplicationInheritsTheSameConnectorIdentification()
    {
        await using var db = CreateDatabase();
        Seed(db);
        db.BusinessApplications.Add(new BusinessApplication { Id = 14, Code = "LEGACY", Name = "Legada" });
        db.BusinessApplicationConnectors.Add(new BusinessApplicationConnector
        {
            Id = 16, BusinessApplicationId = 14, ConnectorId = 3
        });
        await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = await db.Accounts.SingleAsync();
        var service = new AccessImpactService(db, new NoOpAuditWriter(), null!, null!);

        Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 10,
            "S-1-5-21-100", "GUID-100", "original", "Active", "CN=original", false, default));

        db.ChangeTracker.Clear();
        var relation = await db.AccountTechnicalConnections.AsNoTracking().SingleAsync();
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, relation.ResolutionStatus);
        Assert.Equal(ConnectorAccountIdentification.From(connector, 4).ExternalAccountScope, relation.ExternalScope);
    }

    [Fact]
    public async Task SqlCaptureDoesNotVerifyAnAccountWhenIdentityCannotBeQueried()
    {
        await using var db = CreateDatabase();
        Seed(db);
        await db.SaveChangesAsync();
        db.AccountTechnicalConnections.Remove(await db.AccountTechnicalConnections.SingleAsync());
        var connection = await db.TechnicalConnections.SingleAsync();
        connection.Type = TechnicalConnectionTypes.SqlServer;
        await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = await db.Accounts.SingleAsync();
        var service = new AccessImpactService(db, new NoOpAuditWriter(), null!, null!);

        var resolution = await service.ResolveSqlAccountForCaptureAsync(account, connector, 4, default);
        Assert.Null(resolution.ExternalAccountId);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.TechnicalError, resolution.ObservationStatus);
        Assert.False(await service.VerifyCapturedSqlAccountAsync(account, connector, 15,
            10, account.Username, default));
        Assert.False(await service.VerifyCapturedSqlAccountAsync(account, connector, 4,
            10, account.Username, default));

        db.ChangeTracker.Clear();
        var relation = await db.AccountTechnicalConnections.AsNoTracking().SingleAsync();
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.PendingResolution, relation.ResolutionStatus);
        Assert.Null(relation.ExternalAccountId);
        Assert.Null(relation.LastOperationStatus);
    }

    [Fact]
    public async Task DirectoryCaptureCanAttachItsOwnLegacyAccountWithoutPriorConnection()
    {
        await using var db = CreateDatabase();
        Seed(db);
        await db.SaveChangesAsync();
        db.AccountTechnicalConnections.Remove(await db.AccountTechnicalConnections.SingleAsync());
        var account = await db.Accounts.SingleAsync();
        account.Source = "Connector:AD";
        await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var service = new AccessImpactService(db, new NoOpAuditWriter(), null!, null!);

        Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 10,
            "S-1-5-21-100", "GUID-100", "original", "Active", "CN=original", true, default));

        db.ChangeTracker.Clear();
        var relation = await db.AccountTechnicalConnections.AsNoTracking().SingleAsync();
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, relation.ResolutionStatus);
        Assert.Equal("S-1-5-21-100", relation.ExternalAccountId);
    }

    [Fact]
    public async Task ReusedNameWithAnotherSidCannotReplaceVerifiedObject()
    {
        await using var db = CreateDatabase();
        Seed(db);
        await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = await db.Accounts.SingleAsync();
        var service = new AccessImpactService(db, new NoOpAuditWriter(), null!, null!);
        Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 10,
            "S-1-5-21-100", "GUID-100", "original", "Active", "CN=original", false, default));

        Assert.False(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 11,
            "S-1-5-21-999", "GUID-999", "original", "Active", "CN=otro", false, default));

        db.ChangeTracker.Clear();
        var relation = await db.AccountTechnicalConnections.AsNoTracking().SingleAsync();
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Recreated, relation.ResolutionStatus);
        Assert.Equal("S-1-5-21-100", relation.ExternalAccountId);
    }

    [Fact]
    public async Task SameStableIdentityOnTwoInternalAccountsIsBlockedAsConflict()
    {
        await using var db = CreateDatabase();
        Seed(db);
        db.Accounts.Add(new Account { Id = 8, TechnicalPlatformId = 1, Username = "duplicada" });
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
        {
            Id = 9, AccountId = 8, TechnicalConnectionId = 2, ConnectorId = 3,
            ExternalAccountId = "S-1-5-21-100", ExternalAccountIdType = "SID",
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
        });
        await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = await db.Accounts.SingleAsync(x => x.Id == 5);
        (await db.AccountTechnicalConnections.SingleAsync(x => x.Id == 9)).ExternalScope = ConnectorAccountIdentification.From(connector, 4).ExternalAccountScope;
        await db.SaveChangesAsync();
        var service = new AccessImpactService(db, new NoOpAuditWriter(), null!, null!);

        Assert.False(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 10,
            "S-1-5-21-100", "GUID-100", "original", "Active", "CN=original", false, default));

        db.ChangeTracker.Clear();
        Assert.All(await db.AccountTechnicalConnections.AsNoTracking().ToListAsync(), relation =>
            Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Conflict, relation.ResolutionStatus));
    }

    private static SataxisDbContext CreateDatabase()
        => new(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("captured-identity-" + Guid.NewGuid().ToString("N")).Options);

    private static void Seed(SataxisDbContext db)
    {
        db.AddRange(
            new TechnicalPlatform { Id = 1, Code = "AD", Name = "Directorio" },
            new TechnicalConnection { Id = 2, TechnicalPlatformId = 1, Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
                Code = "AD", Name = "AD" },
            new Connector { Id = 3, TechnicalConnectionId = 2, Code = "AD", Name = "Conector AD" },
            new BusinessApplication { Id = 4, Code = "APP", Name = "Aplicación" },
            new BusinessApplicationConnector { Id = 6, BusinessApplicationId = 4, ConnectorId = 3,
                },
            new Account { Id = 5, TechnicalPlatformId = 1, Username = "original", Source = "Manual" },
            new AccountTechnicalConnection { Id = 7, AccountId = 5, TechnicalConnectionId = 2, ConnectorId = 3,
                Source = "Manual", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution });
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => Task.CompletedTask;
    }
}
