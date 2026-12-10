using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class CapturedExternalAccountIdentityTests
{
    [Fact]
    public async Task DirectoryScopeMaintenancePreservesTheIdentityEpochAndItsEvidenceHistory()
    {
        await using var db = CreateDatabase();
        Seed(db);
        await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = await db.Accounts.SingleAsync();
        var service = new AccessImpactService(db, new NoOpAuditWriter(), null!, null!);
        var objectGuid = Guid.NewGuid().ToString();
        Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 10,
            "S-1-5-21-100", objectGuid, "original", "Active", "CN=original", false, default));
        var revision = account.IdentityRevision;
        var oldScope = (await db.AccountTechnicalConnections.SingleAsync()).ExternalScope;

        connector.TechnicalConnection.ConfigurationJson = "{\"server\":\"otro-alias.invalid\"}";
        await db.SaveChangesAsync();
        var trackedIdentity = await db.AccountTechnicalConnections.SingleAsync();
        var currentScope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        var currentEvidence = JsonSerializer.Serialize(new { objectGuid, connectorRunId = 11 });
        Assert.True(AccountIdentityContinuity.CanRevalidate(trackedIdentity, "S-1-5-21-100", "SID", currentEvidence));
        trackedIdentity.ResolutionEvidenceJson = AccountIdentityContinuity.PreserveEvidence(trackedIdentity, currentEvidence, currentScope);
        trackedIdentity.ExternalScope = currentScope;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(revision, (await db.Accounts.SingleAsync()).IdentityRevision);
        var identity = await db.AccountTechnicalConnections.SingleAsync();
        Assert.NotEqual(oldScope, identity.ExternalScope);
        using var evidence = JsonDocument.Parse(identity.ResolutionEvidenceJson);
        var history = Assert.Single(evidence.RootElement.GetProperty("maintenanceHistory").EnumerateArray());
        Assert.Equal(oldScope, history.GetProperty("externalScope").GetString());
        Assert.Equal(objectGuid, history.GetProperty("evidence").GetProperty("objectGuid").GetString());
    }

    [Fact]
    public async Task ScopeChangeWithoutObjectProofStillRotatesTheIdentityEpoch()
    {
        await using var db = CreateDatabase();
        Seed(db);
        await db.SaveChangesAsync();
        var identity = await db.AccountTechnicalConnections.SingleAsync();
        identity.ExternalAccountId = "S-1-5-21-100";
        identity.ExternalAccountIdType = "SID";
        identity.ObservedAccountName = "original";
        identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        identity.ExternalScope = "anterior";
        await db.SaveChangesAsync();
        var before = (await db.Accounts.SingleAsync()).IdentityRevision;
        identity.ExternalScope = "otro-origen";
        await db.SaveChangesAsync();
        Assert.NotEqual(before, (await db.Accounts.SingleAsync()).IdentityRevision);
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("objectGuid")]
    [InlineData("sid")]
    [InlineData("missingProof")]
    public async Task RealDirectoryIdentityChangesStillRotateTheEpochEvenWhenTheNameOrProofReturns(string change)
    {
        await using var db = CreateDatabase();
        Seed(db);
        await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = await db.Accounts.SingleAsync();
        var service = new AccessImpactService(db, new NoOpAuditWriter(), null!, null!);
        var objectGuid = Guid.NewGuid().ToString();
        Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 10,
            "S-1-5-21-100", objectGuid, "original", "Active", "CN=original", false, default));
        var original = account.IdentityRevision;
        var identity = await db.AccountTechnicalConnections.SingleAsync();
        var oldEvidence = identity.ResolutionEvidenceJson;
        if (change == "rename")
        {
            Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 11,
                "S-1-5-21-100", objectGuid, "renombrada", "Active", "CN=renombrada", false, default));
            Assert.NotEqual(original, account.IdentityRevision);
            Assert.True(await service.VerifyCapturedActiveDirectoryAccountAsync(account, connector, 12,
                "S-1-5-21-100", objectGuid, "original", "Active", "CN=original", false, default));
        }
        else
        {
            // Un ID o una prueba que cambian y vuelven no borran el cambio intermedio.
            if (change == "sid") identity.ExternalAccountId = "S-1-5-21-200";
            else identity.ResolutionEvidenceJson = change == "objectGuid"
                ? JsonSerializer.Serialize(new { objectGuid = Guid.NewGuid() }) : "{}";
            await db.SaveChangesAsync();
            Assert.NotEqual(original, account.IdentityRevision);
            identity.ExternalAccountId = "S-1-5-21-100";
            identity.ResolutionEvidenceJson = oldEvidence;
            await db.SaveChangesAsync();
        }
        db.ChangeTracker.Clear();
        Assert.NotEqual(original, (await db.Accounts.SingleAsync()).IdentityRevision);
        Assert.Equal("original", (await db.AccountTechnicalConnections.SingleAsync()).ObservedAccountName);
    }
}
