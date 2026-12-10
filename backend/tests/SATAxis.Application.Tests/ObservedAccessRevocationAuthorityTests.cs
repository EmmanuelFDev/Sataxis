using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ObservedAccessRevocationAuthorityTests
{
    [Theory]
    [InlineData("SapRoleCompositeAssignment", false)]
    [InlineData("SapRoleCompositeAssignment", true)]
    public async Task SapInheritedEvidenceCannotAuthorizeOrReuseDirectRevocation(string source, bool existingTask)
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        // La fuente congelada sigue diciendo PlatformConnector: manda la evidencia persistida.
        (await db.DetectedTechnicalAccesses.SingleAsync()).Source = source;
        await db.SaveChangesAsync();
        Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db, await db.AccessRemediationTasks.SingleAsync(), default));
        if (!existingTask)
        {
            db.AccessRemediationTasks.Remove(await db.AccessRemediationTasks.SingleAsync());
            await db.SaveChangesAsync();
        }
        var item = await db.CertificationItems.SingleAsync();
        var service = new AccessRemediationTaskService(db, new NoOpAuditWriter(), null!, null!);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(
            new CreateAccessRemediationRequest(null, null, item.PublicId, "GovernedPermissionRevoke", "Revoke", IsAutomatic: true)));
        Assert.Contains("No revocar directamente", error.Message);
        Assert.Equal(existingTask ? 1 : 0, await db.AccessRemediationTasks.CountAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Fact]
    public async Task SapMixedEvidenceCanAuthorizeRevokingOnlyTheDirectAssignment()
    {
        await using var db = CreateDatabase(); Seed(db, "S-1-5-21-100"); await db.SaveChangesAsync();
        (await db.DetectedTechnicalAccesses.SingleAsync()).Source = "SapRoleMixedAssignment";
        await db.SaveChangesAsync();
        Assert.True(await ObservedAccessRevocationAuthority.IsValidAsync(db, await db.AccessRemediationTasks.SingleAsync(), default));
    }

    [Theory]
    [InlineData("S-1-5-21-100", true)]
    [InlineData("S-1-5-21-999", false)]
    public async Task ObservedExcessWithoutRecipientRequiresMatchingVerifiedIdentity(string sid, bool authorized)
    {
        await using var db = CreateDatabase();
        Seed(db, sid);
        await db.SaveChangesAsync();

        var task = await db.AccessRemediationTasks.SingleAsync();
        Assert.Equal(authorized, await ObservedAccessRevocationAuthority.IsValidAsync(db, task, default));
    }

    [Theory]
    [InlineData(CertificationAccessComparisonResults.NotEvaluable)]
    [InlineData(CertificationAccessComparisonResults.Missing)]
    public async Task NonExcessFindingCannotAuthorizeObservedRevocation(string result)
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        (await db.CertificationItems.IgnoreQueryFilters().SingleAsync()).AccessComparisonResult = result;
        await db.SaveChangesAsync();

        Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db,
            await db.AccessRemediationTasks.SingleAsync(), default));
    }

    [Fact]
    public async Task PendingIdentityCannotAuthorizeObservedRevocation()
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        (await db.AccountTechnicalConnections.SingleAsync()).ResolutionStatus =
            AccountTechnicalConnectionResolutionStatuses.PendingResolution;
        await db.SaveChangesAsync();

        Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db,
            await db.AccessRemediationTasks.SingleAsync(), default));
    }

    [Fact]
    public async Task ChangedObservedIdentityCannotAuthorizeObservedRevocation()
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        (await db.DetectedAccounts.SingleAsync()).RawJson = "{\"SecurityIdentifier\":\"S-1-5-21-999\"}";
        await db.SaveChangesAsync();

        Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db,
            await db.AccessRemediationTasks.SingleAsync(), default));
    }

    [Fact]
    public async Task StaleConnectorRunCannotAuthorizeObservedRevocation()
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        (await db.DetectedTechnicalAccesses.SingleAsync()).ConnectorRunId = 99;
        await db.SaveChangesAsync();

        Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db,
            await db.AccessRemediationTasks.SingleAsync(), default));
    }

    [Fact]
    public async Task ClosedDeviationCannotAuthorizeObservedRevocation()
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        (await db.AccessDeviations.SingleAsync()).Status = AccessDeviationStatuses.Closed;
        await db.SaveChangesAsync();

        Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db,
            await db.AccessRemediationTasks.SingleAsync(), default));
    }

    [Fact]
    public async Task SharedPhysicalResourceCannotAuthorizeObservedRevocation()
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        db.TechnicalPermissions.Add(new TechnicalPermission { Id = 19, BusinessApplicationId = 4,
            ConnectorId = 3, TechnicalAccessResourceId = 8, Code = "OTRO", Name = "Otro permiso" });
        await db.SaveChangesAsync();

        Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db,
            await db.AccessRemediationTasks.SingleAsync(), default));
    }

    [Theory]
    [InlineData("SqlEntitlementTable", "733", "652", true)]
    [InlineData("SqlEntitlementTable", "652", "652", false)]
    [InlineData("SqlEntitlementTable", "733", "812", false)]
    [InlineData("SqlCustomCommand", "Otra sede", "Sede original", true)]
    [InlineData("SqlCustomCommand", "Sede original", "Sede original", false)]
    [InlineData("SqlCustomCommand", "Otra sede", null, false)]
    public async Task SqlRevocationChecksPhysicalScopeOfBothCatalogAndEvidence(
        string mechanism, string otherScope, string? observedScope, bool authorized)
    {
        await using var db = CreateDatabase();
        Seed(db, "persona");
        await db.SaveChangesAsync();

        (await db.TechnicalConnections.SingleAsync()).Type = TechnicalConnectionTypes.SqlServer;
        (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountIdType = "Login";
        (await db.DetectedAccounts.SingleAsync()).ExternalId = "persona";
        var table = new ConnectorAccessMechanismConfiguration { Table = "RoleUsuarios",
            AccessColumn = "RolID", ApplicationColumn = "SisID", ApplicationIdentifierType = "Int32" };
        string? Scope(string? value) => mechanism == "SqlEntitlementTable" && value is not null
            ? SqlTableApplicationIdentifier.Scope(table, value) : value;

        var resource = await db.TechnicalAccessResources.SingleAsync();
        resource.ExternalReferenceType = mechanism;
        resource.ExternalReference = "4";
        resource.ExternalScope = Scope(mechanism == "SqlEntitlementTable" ? "652" : "Sede original");
        resource.ResolvedExternalReference = SqlCustomAccessIdentity.Resolve("SoftwareSecurity", "4", resource.ExternalScope);
        var observed = await db.DetectedTechnicalAccesses.SingleAsync();
        // Como en la captura de permisos, el identificador mostrado puede ser un código de catálogo.
        observed.ExternalTechnicalAccessId = observed.TechnicalAccessCode;
        observed.Source = "SQLPermission";
        observed.RawJson = JsonSerializer.Serialize(new
        {
            evidence = JsonSerializer.Serialize(new ExternalSqlAccessObservation(
                "persona", "652", "4", "", mechanism, Scope(observedScope)))
        });
        var item = await db.CertificationItems.SingleAsync();
        item.ObservedAccessSourcesJson = JsonSerializer.Serialize(new[]
        {
            new CertificationObservedSource("PlatformConnector", 3, 10, observed.ExternalTechnicalAccessId,
                "SQL", DateTimeOffset.UtcNow, "normalized-access:12")
        });
        var otherResource = new TechnicalAccessResource { Id = 20, TechnicalConnectionId = 2,
            BusinessApplicationId = 19, Code = "RES-OTRO", ExternalReference = "SQL:4",
            ExternalReferenceType = mechanism, ExternalScope = Scope(otherScope) };
        // Un alias sin resolver en otro Conector de la misma Conexión también debe bloquear la baja.
        db.AddRange(new BusinessApplication { Id = 19, Code = "OTRA-APP", Name = "Otra aplicación" },
            new Connector { Id = 21, TechnicalConnectionId = 2, Code = "OTRO-CON", Name = "Otro conector" },
            otherResource,
            new TechnicalRole { Id = 22, BusinessApplicationId = 19, ConnectorId = 21,
                TechnicalAccessResourceId = 20, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                Code = "OTRO-ROL", Name = "Otro rol" });
        await db.SaveChangesAsync();

        var task = await db.AccessRemediationTasks.SingleAsync();
        Assert.Equal(authorized, await ObservedAccessRevocationAuthority.IsValidAsync(db, task, default));
        Assert.Equal(!SqlCustomAccessIdentity.ScopeEquals(resource.ExternalScope, otherResource.ExternalScope),
            await ObservedAccessRevocationAuthority.HasExclusivePhysicalTargetAsync(db, resource,
                task.TechnicalRoleId, task.TechnicalPermissionId, default));
        Assert.True(ObservedAccessRevocationAuthority.MatchesPhysicalReference(resource, resource.ResolvedExternalReference));
        Assert.False(ObservedAccessRevocationAuthority.MatchesPhysicalReference(resource, "4"));
    }

    [Fact]
    public async Task ChangedPhysicalResourceCannotAuthorizeObservedRevocation()
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        (await db.TechnicalAccessResources.SingleAsync()).ExternalReference = "CN=otro-grupo";
        await db.SaveChangesAsync();

        Assert.False(await ObservedAccessRevocationAuthority.IsValidAsync(db,
            await db.AccessRemediationTasks.SingleAsync(), default));
    }

    [Fact]
    public async Task UncertainExternalEffectCannotBeRetriedForObservedRevoke()
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.Status = AccessRemediationStatuses.Failed;
        task.ResultSummary = "{\"externalMutationStarted\":true}";
        await db.SaveChangesAsync();
        var executor = new AccessImpactService(db, new NoOpAuditWriter(),
            new EffectiveAccessCalculationService(db), null!);

        var error = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
                new AutomatedRemediationRequest(IsDryRun: false)));
        Assert.Equal("ACCESS_REMEDIATION_REQUIRES_VERIFICATION", error.ErrorCode);
        Assert.Empty(await db.AutomatedRemediationRuns.ToListAsync());
    }

    [Fact]
    public async Task AutomaticRevokeCanRouteObservedExcessWithoutCreatingRecipient()
    {
        await using var db = CreateDatabase();
        Seed(db, "S-1-5-21-100");
        await db.SaveChangesAsync();
        db.AccessRemediationTasks.Remove(await db.AccessRemediationTasks.SingleAsync());
        await db.SaveChangesAsync();
        var deviation = await db.AccessDeviations.IgnoreQueryFilters().SingleAsync();
        var service = new AccessRemediationTaskService(db, new NoOpAuditWriter(), null!, null!);

        var task = await service.CreateAsync(new CreateAccessRemediationRequest(
            deviation.PublicId, null, null, "GovernedPermissionRevoke", "Revoke",
            IsAutomatic: true));

        Assert.Null(task.ApplicationConnectorAccountRecipientId);
        Assert.Equal(7, task.AccountTechnicalConnectionId);
        Assert.True(task.IsAutomatic);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync());
    }

    private static SataxisDbContext CreateDatabase()
        => new(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("observed-revoke-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    private static void Seed(SataxisDbContext db, string relationSid)
    {
        db.AddRange(
            new TechnicalPlatform { Id = 1, Code = "AD", Name = "Directorio" },
            new TechnicalConnection { Id = 2, TechnicalPlatformId = 1, Code = "AD", Name = "AD" },
            new Connector { Id = 3, TechnicalConnectionId = 2, Code = "AD", Name = "Conector AD" },
            new BusinessApplication { Id = 4, Code = "APP", Name = "Aplicación" },
            new BusinessApplicationConnector { Id = 18, BusinessApplicationId = 4, ConnectorId = 3 },
            new Person { Id = 5, EmployeeNumber = "P-1", FirstName = "Persona", LastName = "Prueba" },
            new Account { Id = 6, PersonId = 5, TechnicalPlatformId = 1, Username = "persona" },
            new AccountTechnicalConnection { ConnectorId = 3, Id = 7, AccountId = 6, TechnicalConnectionId = 2,
                ExternalAccountId = relationSid, ExternalAccountIdType = "SID",
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified },
            new TechnicalAccessResource { Id = 8, BusinessApplicationId = 4, TechnicalConnectionId = 2,
                Code = "RES", ExternalReference = "CN=grupo" },
            new TechnicalPermission { Id = 9, BusinessApplicationId = 4, ConnectorId = 3,
                TechnicalAccessResourceId = 8, Code = "PERM", Name = "Permiso" },
            new ConnectorRun { Id = 10, ConnectorId = 3, TechnicalConnectionId = 2, TechnicalPlatformId = 1 },
            new DetectedAccount { Id = 11, ConnectorRunId = 10, AccountId = 6, PersonId = 5,
                ExternalId = "GUID-1", Username = "persona",
                RawJson = "{\"SecurityIdentifier\":\"S-1-5-21-100\"}" },
            new DetectedTechnicalAccess { Id = 12, ConnectorRunId = 10, AccountId = 6, PersonId = 5,
                TechnicalPlatformId = 1, BusinessApplicationId = 4, TechnicalPermissionId = 9,
                ExternalTechnicalAccessId = "CN=grupo", TechnicalAccessCode = "PERM" },
            new CertificationCampaign { Id = 13 },
            new CertificationCampaignRun { Id = 14, CertificationCampaignId = 13 },
            new CertificationItem { Id = 15, CertificationCampaignId = 13, CertificationCampaignRunId = 14,
                PersonId = 5, AccountId = 6, BusinessApplicationId = 4, TechnicalPlatformId = 1,
                TechnicalPermissionId = 9, IsObservedAccess = true,
                AccessComparisonResult = CertificationAccessComparisonResults.Excess,
                ObservedAccessSourcesJson = JsonSerializer.Serialize(new[] {
                    new CertificationObservedSource("PlatformConnector", 3, 10, "CN=grupo", "AD",
                        DateTimeOffset.UtcNow, "normalized-access:12") }) },
            new AccessDeviation { Id = 16, CertificationCampaignId = 13, CertificationItemId = 15,
                PersonId = 5, AccountId = 6, BusinessApplicationId = 4, TechnicalPlatformId = 1,
                TechnicalPermissionId = 9, DeviationType = AccessDeviationTypes.UnauthorizedAccess,
                Status = AccessDeviationStatuses.Open },
            new AccessRemediationTask { Id = 17, AccessDeviationId = 16, CertificationCampaignId = 13,
                CertificationItemId = 15, PersonId = 5, AccountId = 6, BusinessApplicationId = 4,
                TechnicalPlatformId = 1, ConnectorId = 3, AccountTechnicalConnectionId = 7,
                TechnicalPermissionId = 9, RemediationType = "GovernedPermissionRevoke" });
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
