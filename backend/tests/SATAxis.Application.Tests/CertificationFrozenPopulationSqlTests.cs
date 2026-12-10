using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationFrozenPopulationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task CompanyCutKeepsPeopleAccountsCaptureAndSealedEvidenceAligned(bool discovery, bool binding)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, binding);
        await using var db = fixture.CreateContext();
        var capture = new ScopeCapture();
        await Service(db, capture, discovery).ExecuteAsync(seed.CampaignId, "Prueba de población congelada");

        var run = await db.CertificationCampaignRuns.AsNoTracking().SingleAsync();
        using var snapshot = JsonDocument.Parse(run.ScopeSnapshotJson);
        Assert.Equal(new[] { seed.OwnerId }, Ids(snapshot, "personIds"));
        Assert.Equal(seed.OwnedAccountIds, Ids(snapshot, "accountIds"));
        Assert.Equal(seed.OwnedAccountIds, Ids(snapshot, "evidenceAccountIds"));
        Assert.Single(snapshot.RootElement.GetProperty("personContexts").EnumerateArray());
        Assert.Contains("1 Identidad", Summary(snapshot));
        Assert.Contains("2 Cuentas", Summary(snapshot));
        var captured = Assert.Single(capture.Scopes);
        Assert.Equal([seed.OwnerId], captured.PersonIds.Order());
        Assert.Equal(seed.OwnedAccountIds, captured.AccountIds.Order());
        Assert.True(capture.PopulationResolved);
        if (captured.AccountIdsByConnector is not null)
            Assert.All(captured.AccountIdsByConnector.Values, ids => Assert.Subset(captured.AccountIds.ToHashSet(), ids.ToHashSet()));
        var package = await db.CertificationEvidencePackages.AsNoTracking().SingleAsync();
        Assert.Equal("Sealed", package.Status);
        Assert.Equal(run.ScopeSnapshotJson, package.ScopeSummaryJson);
        Assert.False(await db.CertificationItems.AnyAsync(item => item.AccountId == seed.OutsideAccountId || item.PersonId == seed.OutsidePersonId));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PersonExclusionChangesNewCertificationAndPreservesSealedRunAndEvidence(bool inherited)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var person = await db.Persons.SingleAsync(x => x.Id == seed.OwnerId);
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync(x => x.PersonId == person.Id);
        var pair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == assignment.OrganizationUnitPositionId);
        var link = await db.BusinessApplicationConnectors.SingleAsync();
        var connection = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.OwnedAccountIds[0]);
        var resource = new TechnicalAccessResource { Code = "CERRADA-RECURSO", TechnicalConnectionId = connection.TechnicalConnectionId };
        var labor = new LaborRole { Code = "CERRADA-LABORAL", Name = "Rol de la posición" };
        db.AddRange(resource, labor, new ApplicationConnectorAccountRecipient
        {
            PersonId = person.Id, BusinessApplicationConnectorId = link.Id, AccountTechnicalConnectionId = connection.Id
        });
        await db.SaveChangesAsync();
        var permission = new TechnicalPermission
        {
            Code = "CERRADA-EXCL", Name = "Acceso que luego se excluye", Status = "Active",
            BusinessApplicationId = link.BusinessApplicationId, ConnectorId = link.ConnectorId, TechnicalAccessResourceId = resource.Id
        };
        var retained = new TechnicalPermission
        {
            Code = "CERRADA-FIJO", Name = "Acceso que se conserva", Status = "Active",
            BusinessApplicationId = link.BusinessApplicationId, ConnectorId = link.ConnectorId, TechnicalAccessResourceId = resource.Id
        };
        db.AddRange(permission, retained, new PositionLaborRole { PositionId = pair.PositionId, LaborRoleId = labor.Id });
        await db.SaveChangesAsync();
        TechnicalRole? container = null;
        if (inherited)
        {
            container = new TechnicalRole { Code = "CERRADA-CONTENEDOR", Name = "Contenedor de permisos",
                MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer };
            db.Add(container);
            await db.SaveChangesAsync();
            db.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = container.Id },
                new TechnicalRolePermission { TechnicalRoleId = container.Id, TechnicalPermissionId = permission.Id },
                new TechnicalRolePermission { TechnicalRoleId = container.Id, TechnicalPermissionId = retained.Id });
        }
        else
        {
            db.AddRange(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = permission.Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = retained.Id });
        }
        await db.SaveChangesAsync();

        var service = Service(db, new ScopeCapture(), discovery: false);
        await service.ExecuteAsync(seed.CampaignId, "Ejecución anterior a la exclusión");
        var oldRun = await db.CertificationCampaignRuns.AsNoTracking().SingleAsync();
        var oldPackage = await db.CertificationEvidencePackages.AsNoTracking().SingleAsync();
        Assert.Equal("Sealed", oldPackage.Status);
        Assert.NotEmpty(oldPackage.IntegrityHash);
        var oldItems = await db.CertificationItems.AsNoTracking().Where(x => x.CertificationCampaignRunId == oldRun.Id)
            .OrderBy(x => x.Id).ToArrayAsync();
        Assert.Contains(oldItems, x => x.PersonId == person.Id && x.TechnicalPermissionId == permission.Id && x.IsExpectedAccess);
        var history = await service.GetRunAsync(oldRun.PublicId);
        Assert.NotNull(history);
        var oldDetail = JsonSerializer.Serialize(history);
        var oldEvidence = await db.Set<CertificationEvidencePackageItem>().AsNoTracking()
            .Where(x => x.CertificationEvidencePackageId == oldPackage.Id).OrderBy(x => x.Id).ToArrayAsync();
        Assert.NotEmpty(oldEvidence);

        var editor = new PersonAccessExclusionService(db, PartialUpdateSqlFixture.Audit(db));
        var request = new PersonAccessExclusionRequest(person.PublicId, "Position", assignment.PublicId);
        var preview = await editor.PreviewAsync(request, default);
        await editor.SaveAsync(request with { Selection = new([new("TechnicalPermission", permission.PublicId)],
            "Excluir del puesto después del cierre", preview.Version) }, default);
        var previous = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == seed.CampaignId);
        var next = new CertificationCampaign
        {
            Code = "CERRADA-NUEVA", Name = "Campaña posterior", CompanyId = previous.CompanyId,
            OwnerPersonId = previous.OwnerPersonId, Status = CertificationCampaignStatuses.Scheduled, ScopeJson = previous.ScopeJson
        };
        db.Add(next);
        await db.SaveChangesAsync();
        await service.ExecuteAsync(next.PublicId, "Ejecución posterior a la exclusión");
        var newRun = await db.CertificationCampaignRuns.AsNoTracking().SingleAsync(x => x.CertificationCampaignId == next.Id);
        var newItems = await db.CertificationItems.AsNoTracking().Where(x => x.CertificationCampaignRunId == newRun.Id).ToArrayAsync();
        Assert.DoesNotContain(newItems, x => x.PersonId == person.Id && x.TechnicalPermissionId == permission.Id && x.IsExpectedAccess);
        Assert.Contains(newItems, x => x.PersonId == person.Id && x.TechnicalPermissionId == retained.Id && x.IsExpectedAccess);

        if (container is not null)
        {
            var workspace = new PersonWorkspaceQueryService(db, new EffectiveAccessCalculationService(db));
            var response = await workspace.GetAccessSummaryAsync(person.PublicId);
            var model = JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                .GetProperty("effectiveAccess");
            var row = Assert.Single(model.GetProperty("roles").EnumerateArray(), x => x.GetProperty("id").GetGuid() == container.PublicId);
            var target = Assert.Single(row.GetProperty("physicalTargets").EnumerateArray());
            Assert.Equal(retained.PublicId, target.GetProperty("id").GetGuid());
        }

        db.ChangeTracker.Clear();
        Assert.Equal(oldDetail, JsonSerializer.Serialize(await service.GetRunAsync(oldRun.PublicId)));
        Assert.Equal(JsonSerializer.Serialize(oldItems), JsonSerializer.Serialize(await db.CertificationItems.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == oldRun.Id).OrderBy(x => x.Id).ToArrayAsync()));
        Assert.Equal(JsonSerializer.Serialize(oldEvidence), JsonSerializer.Serialize(await db.Set<CertificationEvidencePackageItem>().AsNoTracking()
            .Where(x => x.CertificationEvidencePackageId == oldPackage.Id).OrderBy(x => x.Id).ToArrayAsync()));
        var unchanged = await db.CertificationEvidencePackages.AsNoTracking().SingleAsync(x => x.Id == oldPackage.Id);
        Assert.Equal(oldPackage.IntegrityHash, unchanged.IntegrityHash);
        Assert.Equal(oldPackage.ScopeSummaryJson, unchanged.ScopeSummaryJson);
        Assert.Equal("Sealed", unchanged.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EmptyCompanyPopulationNeverBecomesAnUnfilteredCaptureOrEvaluation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var outside = await db.Persons.SingleAsync(person => person.Id == seed.OutsidePersonId);
        campaign.ScopeJson = Definition(CertificationOrganizationalDimensionTypes.Person, outside.PublicId);
        await db.SaveChangesAsync();
        var capture = new ScopeCapture();
        await Service(db, capture, discovery: true).ExecuteAsync(seed.CampaignId, "Prueba de población vacía");

        var run = await db.CertificationCampaignRuns.AsNoTracking().SingleAsync();
        using var snapshot = JsonDocument.Parse(run.ScopeSnapshotJson);
        Assert.Empty(Ids(snapshot, "personIds"));
        Assert.Empty(Ids(snapshot, "accountIds"));
        Assert.Empty(Ids(snapshot, "evidenceAccountIds"));
        Assert.Empty(snapshot.RootElement.GetProperty("personContexts").EnumerateArray());
        Assert.Contains("0 Identidades", Summary(snapshot));
        Assert.True(capture.PopulationResolved);
        Assert.All(capture.Scopes, scope => { Assert.Empty(scope.PersonIds); Assert.Empty(scope.AccountIds); });
        Assert.False(await db.CertificationItems.AnyAsync());
        Assert.False(await db.AccountDiscoveryExecutions.AnyAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LegacyPersonDimensionsFreezeDerivedAccountsWithoutDiscovery()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var people = await db.Persons.Select(person => person.PublicId).ToArrayAsync();
        campaign.ScopeJson = JsonSerializer.Serialize(new { dimensions = new[] { new { type = "Person", ids = people } } });
        await db.SaveChangesAsync();
        var capture = new ScopeCapture();
        await Service(db, capture, discovery: false).ExecuteAsync(seed.CampaignId, "Prueba de dimensión de Persona");
        using var snapshot = JsonDocument.Parse((await db.CertificationCampaignRuns.AsNoTracking().SingleAsync()).ScopeSnapshotJson);
        Assert.Equal(new[] { seed.OwnerId }, Ids(snapshot, "personIds"));
        Assert.Equal(seed.OwnedAccountIds, Ids(snapshot, "accountIds"));
        Assert.Equal(seed.OwnedAccountIds, Ids(snapshot, "evidenceAccountIds"));
        Assert.Equal(seed.OwnedAccountIds, Assert.Single(capture.Scopes).AccountIds.Order());
        Assert.Contains("2 Cuentas", Summary(snapshot));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LegacyPersonIdsDoNotTurnDerivedAccountsIntoExplicitSelection()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var owner = await db.Persons.SingleAsync(person => person.Id == seed.OwnerId);
        var application = await db.BusinessApplications.SingleAsync();
        campaign.ScopeJson = JsonSerializer.Serialize(new
        { personIds = new[] { owner.PublicId }, businessApplicationIds = new[] { application.PublicId } });
        await db.SaveChangesAsync();
        var capture = new ScopeCapture();
        await Service(db, capture, discovery: true).ExecuteAsync(seed.CampaignId, "Prueba de IDs derivados");
        Assert.Single(await db.AccountDiscoveryExecutions.ToArrayAsync());
        Assert.Equal(seed.OwnedAccountIds, Assert.Single(capture.Scopes).AccountIds.Order());
        using var snapshot = JsonDocument.Parse((await db.CertificationCampaignRuns.AsNoTracking().SingleAsync()).ScopeSnapshotJson);
        Assert.False(snapshot.RootElement.GetProperty("accountSelectionExplicit").GetBoolean());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExplicitAccountsDoNotExpandToOtherAccountsOfTheirOwnerAndKeepUnownedSelection()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var selected = await db.Accounts.Where(account => account.Id == seed.OwnedAccountIds[0] || account.Id == seed.UnownedAccountId)
            .OrderBy(account => account.Id).ToArrayAsync();
        campaign.ScopeJson = JsonSerializer.Serialize(new { dimensions = new[] { new { type = "Account", ids = selected.Select(account => account.PublicId) } } });
        await db.SaveChangesAsync();
        var capture = new ScopeCapture();
        await Service(db, capture, discovery: true).ExecuteAsync(seed.CampaignId, "Prueba de selección explícita");

        var scope = Assert.Single(capture.Scopes);
        Assert.Equal(selected.Select(account => account.Id).Order(), scope.AccountIds.Order());
        Assert.DoesNotContain(seed.OwnedAccountIds[1], scope.AccountIds);
        Assert.False(await db.AccountDiscoveryExecutions.AnyAsync());
        using var snapshot = JsonDocument.Parse((await db.CertificationCampaignRuns.AsNoTracking().SingleAsync()).ScopeSnapshotJson);
        Assert.Equal(new[] { seed.OwnerId }, Ids(snapshot, "personIds"));
        Assert.Equal(scope.AccountIds.Order(), Ids(snapshot, "accountIds"));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnownedOnlySelectionDoesNotFreezeEveryPersonInTheCompany(bool dimension)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var account = await db.Accounts.SingleAsync(account => account.Id == seed.UnownedAccountId);
        campaign.ScopeJson = dimension
            ? JsonSerializer.Serialize(new { dimensions = new[] { new { type = "Account", ids = new[] { account.PublicId } } } })
            : JsonSerializer.Serialize(new { accountIds = new[] { account.PublicId } });
        await db.SaveChangesAsync();
        var capture = new ScopeCapture();
        await Service(db, capture, discovery: true).ExecuteAsync(seed.CampaignId, "Prueba de Cuenta sin titular");
        var scope = Assert.Single(capture.Scopes);
        Assert.Empty(scope.PersonIds);
        Assert.Equal([seed.UnownedAccountId], scope.AccountIds.Order());
        using var snapshot = JsonDocument.Parse((await db.CertificationCampaignRuns.AsNoTracking().SingleAsync()).ScopeSnapshotJson);
        Assert.Empty(snapshot.RootElement.GetProperty("personContexts").EnumerateArray());
        Assert.False(await db.CertificationItems.AnyAsync());
    }

    private static long[] Ids(JsonDocument document, string property) => document.RootElement.GetProperty(property)
        .EnumerateArray().Select(value => value.GetInt64()).Order().ToArray();

    private static string? Summary(JsonDocument document) => document.RootElement.EnumerateObject()
        .Single(property => property.Name.Equals("summary", StringComparison.OrdinalIgnoreCase)).Value.GetString();

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryKeepsFrozenPeopleAndConnectorTargetsWhenCurrentCompanyChanges(bool discovery)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        if (!discovery)
        {
            var campaign = await db.CertificationCampaigns.SingleAsync();
            var personId = await db.Persons.Where(person => person.Id == seed.OwnerId).Select(person => person.PublicId).SingleAsync();
            var applicationId = await db.BusinessApplications.Select(application => application.PublicId).SingleAsync();
            campaign.ScopeJson = JsonSerializer.Serialize(new { personIds = new[] { personId }, businessApplicationIds = new[] { applicationId } });
            await db.SaveChangesAsync();
        }
        var connectorId = await db.Connectors.Select(connector => connector.PublicId).SingleAsync();
        var capture = new ScopeCapture(connectorId);
        await Service(db, capture, discovery).ExecuteAsync(seed.CampaignId, "Primera ejecución de prueba");
        var original = await db.CertificationCampaignRuns.AsNoTracking().SingleAsync();
        var originalSnapshot = original.ScopeSnapshotJson;
        var owner = await db.Persons.SingleAsync(person => person.Id == seed.OwnerId);
        owner.CompanyId = null;
        await db.SaveChangesAsync();

        // Sin enriquecimiento adicional, la lectura del snapshot debe conservar incluso el mapa por Conector.
        await Service(db, capture, discovery: false).RetryFailedSourcesAsync(original.PublicId, "Reintento de prueba");
        var retryScope = capture.Scopes.Last();
        Assert.Equal([seed.OwnerId], retryScope.PersonIds.Order());
        Assert.Equal(seed.OwnedAccountIds, retryScope.AccountIds.Order());
        if (discovery) Assert.NotNull(retryScope.AccountIdsByConnector);
        Assert.Equal(capture.Scopes[0].BusinessApplicationIds.Order(), retryScope.BusinessApplicationIds.Order());
        Assert.Equal(capture.Scopes[0].TechnicalPlatformIds.Order(), retryScope.TechnicalPlatformIds.Order());
        Assert.Equal(originalSnapshot, (await db.CertificationCampaignRuns.AsNoTracking().SingleAsync(run => run.Id == original.Id)).ScopeSnapshotJson);
        using var retrySnapshot = JsonDocument.Parse((await db.CertificationCampaignRuns.AsNoTracking().SingleAsync(run => run.Id != original.Id)).ScopeSnapshotJson);
        using var firstSnapshot = JsonDocument.Parse(originalSnapshot);
        Assert.Equal(firstSnapshot.RootElement.GetProperty("personContexts").GetRawText(), retrySnapshot.RootElement.GetProperty("personContexts").GetRawText());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RetryRejectsResidualAccountsBeforeNewDiscoveryOrCaptureAndKeepsTheOriginal()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connectorId = await db.Connectors.Select(connector => connector.PublicId).SingleAsync();
        var capture = new ScopeCapture(connectorId);
        var service = Service(db, capture, discovery: true);
        await service.ExecuteAsync(seed.CampaignId, "Primera ejecución de prueba");
        var original = await db.CertificationCampaignRuns.SingleAsync();
        using var document = JsonDocument.Parse(original.ScopeSnapshotJson);
        var values = document.RootElement.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone());
        values["accountIds"] = JsonSerializer.SerializeToElement(seed.OwnedAccountIds.Append(seed.OutsideAccountId));
        values["evidenceAccountIds"] = values["accountIds"];
        original.ScopeSnapshotJson = JsonSerializer.Serialize(values);
        await db.SaveChangesAsync();
        var originalSnapshot = original.ScopeSnapshotJson;
        var discoveries = await db.AccountDiscoveryExecutions.CountAsync();

        var error = await Assert.ThrowsAsync<AccountNamePolicyException>(() =>
            service.RetryFailedSourcesAsync(original.PublicId, "Reintento de prueba"));
        Assert.Contains("fuera de su población", error.Message);
        Assert.Single(capture.Scopes);
        Assert.Equal(discoveries, await db.AccountDiscoveryExecutions.CountAsync());
        Assert.Equal(originalSnapshot, (await db.CertificationCampaignRuns.AsNoTracking().SingleAsync(run => run.Id == original.Id)).ScopeSnapshotJson);
    }

    private static string Definition(string type, Guid id) => JsonSerializer.Serialize(new
    {
        scopeDefinition = new CertificationScopeDefinition(CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(false, [new CertificationOrganizationalDimension(type, [id])]),
            new CertificationTechnicalSelection(true))
    });

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture, bool binding = true)
    {
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "FROZEN", Name = "Empresa seleccionada" };
        var platform = new TechnicalPlatform { Code = "FROZEN", Name = "Plataforma aislada" };
        var app = new BusinessApplication { Code = "FROZEN", Name = "Aplicación aislada" };
        var position = new Position { Code = "CASHIER", Name = "Cajero" };
        var unitType = new OrganizationUnitType { Code = "FROZEN", Name = "Tipo de prueba" };
        db.AddRange(company, platform, app, position, unitType);
        db.SystemParameters.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        var owner = new Person { EmployeeNumber = "IN", FirstName = "Ana", LastName = "Incluida", CompanyId = company.Id };
        var outside = new Person { EmployeeNumber = "OUT", FirstName = "Ana", LastName = "Fuera", CompanyId = null };
        var unit = new OrganizationUnit { Code = "FROZEN", Name = "Unidad", OrganizationUnitTypeId = unitType.Id };
        var connection = new TechnicalConnection { Code = "FROZEN", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
        db.AddRange(owner, outside, unit, connection);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        var connector = new Connector { Code = "FROZEN", Name = "Conector sin acceso externo", TechnicalConnectionId = connection.Id };
        var accounts = new[]
        {
            new Account { PersonId = owner.Id, TechnicalPlatformId = platform.Id, Username = "dentro_1" },
            new Account { PersonId = owner.Id, TechnicalPlatformId = platform.Id, Username = "dentro_2" },
            new Account { PersonId = outside.Id, TechnicalPlatformId = platform.Id, Username = "fuera" },
            new Account { TechnicalPlatformId = platform.Id, Username = "sin_titular" }
        };
        db.AddRange(pair, connector);
        db.AddRange(accounts);
        db.SysUsers.Add(new SysUser { Username = "certifier", DisplayName = "Certificador", PersonId = owner.Id, IsActive = true });
        await db.SaveChangesAsync();
        // Los IDs generados de asociaciones/Conectores se recuperan antes de crear dependientes.
        var connectorPublicId = connector.PublicId;
        var pairPublicId = pair.PublicId;
        var accountPublicIds = accounts.Select(account => account.PublicId).ToArray();
        db.ChangeTracker.Clear();
        connector = await db.Connectors.SingleAsync(item => item.PublicId == connectorPublicId);
        pair = await db.OrganizationUnitPositions.SingleAsync(item => item.PublicId == pairPublicId);
        var persistedAccounts = await db.Accounts.Where(account => accountPublicIds.Contains(account.PublicId)).ToDictionaryAsync(account => account.PublicId);
        accounts = accountPublicIds.Select(id => persistedAccounts[id]).ToArray();
        Assert.True(connector.Id > 0);
        Assert.True(pair.Id > 0);
        foreach (var person in new[] { owner, outside })
            db.PersonOrganizationalAssignments.Add(new PersonOrganizationalAssignment
            { PersonId = person.Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        if (binding) db.BusinessApplicationConnectors.Add(new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id });
        foreach (var account in accounts)
            db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
            { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id });
        var campaign = new CertificationCampaign { Code = "FROZEN", Name = "Campaña de prueba", CompanyId = company.Id,
            OwnerPersonId = owner.Id, Status = CertificationCampaignStatuses.Scheduled, ScopeJson = Definition(CertificationOrganizationalDimensionTypes.Position, position.PublicId) };
        db.Add(campaign);
        await db.SaveChangesAsync();
        return new(campaign.PublicId, owner.Id, outside.Id, accounts.Take(2).Select(account => account.Id).Order().ToArray(), accounts[2].Id, accounts[3].Id);
    }

    private static CertificationCampaignApplicationService Service(SataxisDbContext db, ScopeCapture capture, bool discovery)
    {
        var actor = PartialUpdateSqlFixture.CurrentUser();
        var audit = PartialUpdateSqlFixture.Audit(db);
        AccountDiscoveryService? accountDiscovery = null;
        if (discovery)
        {
            var main = new MainAccountService(db, new AccessChangeTaskApplicationService(db, actor, audit: audit), audit);
            accountDiscovery = new(db, new AccountPolicyService(db, main), new(db), new(db, new PlainProtector()),
                new(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location), audit, actor);
        }
        return new(db, new CertificationEvaluationEngine(), audit, capture, null!, actor,
            scopeResolver: new CertificationScopeResolver(db, new EnterpriseLookupService(db)), accountDiscovery: accountDiscovery);
    }

    private sealed record Seed(Guid CampaignId, long OwnerId, long OutsidePersonId, long[] OwnedAccountIds, long OutsideAccountId, long UnownedAccountId);

    private sealed class PlainProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? value) => value ?? "";
        public string Unprotect(string? value) => value ?? "";
    }

    private sealed class ScopeCapture(Guid? failedConnectorId = null) : IConnectorCaptureService
    {
        public List<CertificationScope> Scopes { get; } = [];
        public bool PopulationResolved { get; private set; }
        public Task<ConnectorTestResultDto> TestAsync(Guid connectorId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConnectorPreviewResultDto> PreviewAsync(Guid connectorId, int limit = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConnectorRunSummaryDto?> CaptureAsync(Guid connectorId, RunConnectorRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(CertificationScope scope,
            CancellationToken cancellationToken = default, bool populationResolved = false, Func<int, int, CancellationToken, Task>? progressCallback = null)
        {
            Scopes.Add(scope);
            PopulationResolved = populationResolved;
            CertificationEvidenceSourceResult[] sources = failedConnectorId.HasValue
                ? [new(failedConnectorId.Value, "FROZEN", "Fuente fallida de prueba", TechnicalConnectionTypes.SqlServer,
                    ConnectorRunStatuses.Failed, null, 0, 0, 1, 0, null, "Fallo controlado sin acceso externo.")]
                : [];
            return Task.FromResult(new CertificationEvidencePreparationResult(!failedConnectorId.HasValue, DateTimeOffset.UtcNow, sources, [], []));
        }
        public Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(CertificationScope scope,
            IReadOnlySet<Guid> connectorIds, CancellationToken cancellationToken = default, bool populationResolved = false,
            Func<int, int, CancellationToken, Task>? progressCallback = null)
            => PrepareCertificationEvidenceAsync(scope, cancellationToken, populationResolved, progressCallback);
    }
}
