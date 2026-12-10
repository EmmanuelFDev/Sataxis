using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TechnicalAccessAssignmentStateServiceTests
{
    [Fact]
    public void AssignmentSourcesUseNoActionAndRecipientIndexesKeepHistoricalRows()
    {
        using var db = CreateDb();

        AssertSourceForeignKey<AccountTechnicalRoleAssignmentSource, AccountTechnicalRoleAssignment>(
            db,
            nameof(AccountTechnicalRoleAssignmentSource.AccountTechnicalRoleAssignmentId));
        AssertSourceForeignKey<AccountTechnicalPermissionAssignmentSource, AccountTechnicalPermissionAssignment>(
            db,
            nameof(AccountTechnicalPermissionAssignmentSource.AccountTechnicalPermissionAssignmentId));
        AssertAssignmentIdentity<AccountTechnicalRoleAssignment>(
            db,
            nameof(AccountTechnicalRoleAssignment.AccountId),
            nameof(AccountTechnicalRoleAssignment.TechnicalRoleId));
        AssertAssignmentIdentity<AccountTechnicalPermissionAssignment>(
            db,
            nameof(AccountTechnicalPermissionAssignment.AccountId),
            nameof(AccountTechnicalPermissionAssignment.TechnicalPermissionId));
        AssertOpenSourceIdentity<AccountTechnicalRoleAssignmentSource>(
            db,
            nameof(AccountTechnicalRoleAssignmentSource.AccountTechnicalRoleAssignmentId));
        AssertOpenSourceIdentity<AccountTechnicalPermissionAssignmentSource>(
            db,
            nameof(AccountTechnicalPermissionAssignmentSource.AccountTechnicalPermissionAssignmentId));
        AssertUnfilteredRecipientIndex<AccountTechnicalRoleAssignment>(db);
        AssertUnfilteredRecipientIndex<AccountTechnicalPermissionAssignment>(db);
    }

    [Fact]
    public async Task DeletedTechnicalAssignmentsAreNotReactivatedOrReused()
    {
        await using var db = CreateDb();
        var roleAssignment = new AccountTechnicalRoleAssignment
        {
            AccountId = 10,
            TechnicalRoleId = 40,
            IsDeleted = true,
            DeletedAt = DateTimeOffset.UtcNow
        };
        var permissionAssignment = new AccountTechnicalPermissionAssignment
        {
            AccountId = 10,
            TechnicalPermissionId = 30,
            IsDeleted = true,
            DeletedAt = DateTimeOffset.UtcNow
        };
        db.AccountTechnicalRoleAssignments.Add(roleAssignment);
        db.AccountTechnicalPermissionAssignments.Add(permissionAssignment);
        await db.SaveChangesAsync();
        var service = new TechnicalAccessAssignmentStateService(db);

        var roleError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SynchronizeRoleJustificationsAsync(10, 20, 40, [], "Prueba"));
        var permissionError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SynchronizePermissionJustificationsAsync(10, 20, 30, [], "Prueba"));

        Assert.Contains("no puede reutilizarse", roleError.Message, StringComparison.Ordinal);
        Assert.Contains("no puede reutilizarse", permissionError.Message, StringComparison.Ordinal);
        Assert.True(roleAssignment.IsDeleted);
        Assert.True(permissionAssignment.IsDeleted);
        Assert.NotNull(roleAssignment.DeletedAt);
        Assert.NotNull(permissionAssignment.DeletedAt);
    }

    [Fact]
    public async Task MultipleJustificationsShareOneAssignmentAndOnlyTheLastOneAllowsPhysicalRevocation()
    {
        await using var db = CreateDb();
        var service = new TechnicalAccessAssignmentStateService(db);
        var first = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment,
            "101",
            "Puesto principal");
        var second = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.PersonAdditionalLaborRoleAssignment,
            "202",
            "Rol laboral adicional");

        await service.RecordVerifiedPermissionStateAsync(10, 20, 30, true, [first, second], "evidencia-1");
        await db.SaveChangesAsync();

        Assert.Single(await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(2, await db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters().CountAsync());
        var assignment = await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.DesiredState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.ObservedState);

        var firstDecision = await service.EvaluatePermissionRevocationAsync(10, 30, [first]);
        Assert.False(firstDecision.PhysicalRevokeRequired);
        Assert.Equal(1, firstDecision.OtherActiveJustificationCount);
        Assert.Single(firstDecision.OtherActiveSourceNames);
        Assert.Equal("Rol laboral adicional", firstDecision.OtherActiveSourceNames[0]);

        await service.ClosePermissionJustificationAsync(10, 30, [first], "El puesto dejó de aplicar.");
        await service.RecordObservedPermissionAsync(
            10,
            30,
            TechnicalAccessAssignmentSourceContext.Observation(
                TechnicalAccessAssignmentSourceTypes.Connector,
                "connector:ad",
                "Active Directory"));
        await db.SaveChangesAsync();

        var lastDecision = await service.EvaluatePermissionRevocationAsync(10, 30, [second]);
        Assert.True(lastDecision.PhysicalRevokeRequired);
        Assert.Equal(0, lastDecision.OtherActiveJustificationCount);

        await service.ClosePermissionJustificationAsync(10, 30, [second], "El último origen dejó de aplicar.");
        await db.SaveChangesAsync();
        assignment = await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, assignment.DesiredState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.ObservedState);
    }

    [Fact]
    public async Task ClosedCausalSourceCanOpenANewPeriodWithoutCreatingAnotherAssignment()
    {
        await using var db = CreateDb();
        var service = new TechnicalAccessAssignmentStateService(db);
        var source = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.Manual,
            "approval:55",
            "Aprobación manual");

        await service.RecordVerifiedRoleStateAsync(10, 20, 40, true, [source], "evidencia-1");
        await db.SaveChangesAsync();
        await service.CloseRoleJustificationAsync(10, 40, [source], "La aprobación fue revocada.");
        await db.SaveChangesAsync();
        await service.RecordVerifiedRoleStateAsync(10, 20, 40, true, [source], "evidencia-2");
        await db.SaveChangesAsync();

        Assert.Single(await db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().ToListAsync());
        var periods = await db.AccountTechnicalRoleAssignmentSources.IgnoreQueryFilters()
            .OrderBy(x => x.ValidFrom)
            .ToListAsync();
        Assert.Equal(2, periods.Count);
        Assert.Single(periods.Where(x => x.ClosedAt is null));
        Assert.Single(periods.Where(x => x.ClosedAt is not null));
    }

    [Fact]
    public async Task SameBusinessSourceThroughTwoRequestedRolesKeepsTwoIndependentRoutes()
    {
        await using var db = CreateDb();
        var service = new TechnicalAccessAssignmentStateService(db);
        var firstRoute = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment,
            "101",
            "Puesto principal",
            sourceRouteKey: "role:501",
            requestedTechnicalRoleId: 501,
            resolutionFingerprint: "resolution-a",
            resolutionPathsJson: "[[501,900]]");
        var secondRoute = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment,
            "101",
            "Puesto principal",
            sourceRouteKey: "role:502",
            requestedTechnicalRoleId: 502,
            resolutionFingerprint: "resolution-a",
            resolutionPathsJson: "[[502,900]]");

        await service.SynchronizePermissionJustificationsAsync(
            10,
            20,
            30,
            [firstRoute, secondRoute],
            "La ruta dejó de aplicar.");
        await db.SaveChangesAsync();

        var sources = await db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters()
            .OrderBy(x => x.SourceRouteKey)
            .ToListAsync();
        Assert.Equal(2, sources.Count);
        Assert.Collection(
            sources,
            source => Assert.Equal("role:501", source.SourceRouteKey),
            source => Assert.Equal("role:502", source.SourceRouteKey));

        var firstDecision = await service.EvaluatePermissionRevocationAsync(10, 30, [firstRoute]);
        Assert.False(firstDecision.PhysicalRevokeRequired);
        Assert.Equal(1, firstDecision.OtherActiveJustificationCount);

        await service.ClosePermissionJustificationAsync(10, 30, [firstRoute], "El primer rol dejó de aplicar.");
        await db.SaveChangesAsync();
        var lastDecision = await service.EvaluatePermissionRevocationAsync(10, 30, [secondRoute]);
        Assert.True(lastDecision.PhysicalRevokeRequired);
    }

    [Fact]
    public async Task ExpirationClosesJustificationButKeepsObservedAccessUntilRemediation()
    {
        await using var db = CreateDb();
        var account = new Account
        {
            PersonId = 77,
            TechnicalPlatformId = 1,
            Username = "mauro",
            NormalizedUsername = "MAURO"
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        var service = new TechnicalAccessAssignmentStateService(db);
        var source = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.Certification,
            "certification-item:90",
            "Certificación temporal",
            validUntil: DateTimeOffset.UtcNow.AddDays(1));
        await service.RecordVerifiedPermissionStateAsync(account.Id, null, 30, true, [source], "evidencia-1");
        await db.SaveChangesAsync();
        var persistedSource = await db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters().SingleAsync();
        persistedSource.ValidUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        var affectedPeople = await service.ExpireDueJustificationsAsync(DateTimeOffset.UtcNow, 10);

        Assert.Single(affectedPeople);
        Assert.Contains(affectedPeople.Keys, x => x.PersonId == 77L && x.AccountId == account.Id);
        var scope = Assert.Single(affectedPeople.Values);
        Assert.Equal(new[] { 30L }, scope.TechnicalPermissionIds);
        Assert.Empty(scope.TechnicalRoleIds);
        Assert.Equal(new[] { account.Id }, scope.AccountIds);
        var assignment = await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, assignment.DesiredState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.ObservedState);
        Assert.Equal(TechnicalAccessAssignmentSourceStatuses.Expired, persistedSource.Status);
        Assert.NotNull(persistedSource.ClosedAt);
    }

    [Fact]
    public async Task AuthoritativeConnectorAbsenceRetiresSyntheticPermissionObservation()
    {
        await using var db = CreateDb();
        var service = new TechnicalAccessAssignmentStateService(db);
        var synthetic = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector,
            "TestPlatformObserved",
            "Plataforma de prueba documentada");
        var connector = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector,
            "connector:ad-nova",
            "Active Directory NOVA");

        await service.RecordObservedPermissionStateAsync(10, 30, true, synthetic);
        await db.SaveChangesAsync();
        await service.RecordObservedPermissionStateAsync(10, 30, false, connector);
        await db.SaveChangesAsync();

        var assignment = await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().SingleAsync();
        var source = await db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, assignment.ObservedState);
        Assert.Equal("Inactive", assignment.Status);
        Assert.Equal(TechnicalAccessAssignmentSourceStatuses.Closed, source.Status);
        Assert.NotNull(source.ClosedAt);
        Assert.Equal(
            "La observación sintética fue reemplazada por una observación autoritativa del Conector.",
            source.ClosureReason);
    }

    [Fact]
    public async Task AuthoritativeConnectorAbsenceRetiresSyntheticRoleObservation()
    {
        await using var db = CreateDb();
        var service = new TechnicalAccessAssignmentStateService(db);
        var synthetic = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector,
            "TestPlatformObserved",
            "Plataforma de prueba documentada");
        var connector = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector,
            "connector:ad-nova",
            "Active Directory NOVA");

        await service.RecordObservedRoleStateAsync(10, 40, true, synthetic);
        await db.SaveChangesAsync();
        await service.RecordObservedRoleStateAsync(10, 40, false, connector);
        await db.SaveChangesAsync();

        var assignment = await db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().SingleAsync();
        var source = await db.AccountTechnicalRoleAssignmentSources.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, assignment.ObservedState);
        Assert.Equal("Inactive", assignment.Status);
        Assert.Equal(TechnicalAccessAssignmentSourceStatuses.Closed, source.Status);
        Assert.NotNull(source.ClosedAt);
    }

    [Fact]
    public async Task AuthoritativeConnectorObservationKeepsOtherRealConnectorObservations()
    {
        await using var db = CreateDb();
        var connector = new Connector { Id = 70, Code = "AD_NOVA", Name = "AD", TechnicalConnectionId = 80 };
        db.AddRange(connector, new TechnicalPermission { Id = 30, ConnectorId = connector.Id,
            BusinessApplicationId = 90, TechnicalAccessResourceId = 100 });
        await db.SaveChangesAsync();
        var service = new TechnicalAccessAssignmentStateService(db);
        var synthetic = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector,
            "TestPlatformObserved",
            "Plataforma de prueba documentada");
        var otherConnector = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector,
            "connector:sql",
            "SQL de respaldo");
        var currentConnector = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector,
            connector.PublicId.ToString("D"),
            "Active Directory NOVA");

        await service.RecordObservedPermissionStateAsync(10, 30, true, synthetic);
        await service.RecordObservedPermissionStateAsync(10, 30, true, otherConnector);
        await db.SaveChangesAsync();
        await service.RecordObservedPermissionStateAsync(10, 30, false, currentConnector);
        await db.SaveChangesAsync();

        var assignment = await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().SingleAsync();
        var sources = await db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters()
            .OrderBy(x => x.SourceReference)
            .ToListAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.ObservedState);
        Assert.Equal("Active", assignment.Status);
        Assert.Equal(2, sources.Count);
        Assert.Single(sources.Where(x => x.SourceReference == "TestPlatformObserved" && x.ClosedAt is not null));
        Assert.Single(sources.Where(x => x.SourceReference == "connector:sql" && x.ClosedAt is null));
    }

    [Fact]
    public async Task PublishedMatrixScopeReplacesOnlyItsOwnJustifications()
    {
        await using var db = CreateDb();
        var service = new TechnicalAccessAssignmentStateService(db);
        var manual = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.Manual,
            "approval:55",
            "Aprobación manual");
        await service.RecordVerifiedRoleStateAsync(10, 20, 40, true, [manual], "evidencia-1");
        await db.SaveChangesAsync();

        var firstMatrixSource = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow,
            "1001",
            "Matriz principal, versión 1, fila 1",
            sourceRouteKey: "matrix:7:connector:8:version:1:row:1001");
        await service.SynchronizeJustificationScopeAsync(
            TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow,
            "matrix:7:",
            [new TechnicalAccessSourceTarget(
                TechnicalRoleResolvedKinds.TechnicalRole,
                10,
                20,
                40,
                firstMatrixSource)],
            closeMissing: true,
            "La Matriz publicada cambió.");
        await db.SaveChangesAsync();

        await service.SynchronizeJustificationScopeAsync(
            TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow,
            "matrix:7:",
            [],
            closeMissing: true,
            "La Matriz publicada dejó de requerir el Rol.");
        await db.SaveChangesAsync();

        var assignment = await db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().SingleAsync();
        var sources = await db.AccountTechnicalRoleAssignmentSources.IgnoreQueryFilters().ToListAsync();
        Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.DesiredState);
        Assert.Single(sources.Where(x => x.SourceType == TechnicalAccessAssignmentSourceTypes.Manual && x.ClosedAt is null));
        Assert.Single(sources.Where(x => x.SourceType == TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow && x.ClosedAt is not null));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task ConnectorAliasesReplaceOnlyCurrentObservationAndKeepJustifications(
        bool roleTarget, bool captureAfterQuery, bool staleQuery)
    {
        await using var db = CreateDb();
        var connector = new Connector { Id = 70, Code = "AD_NOVA", Name = "AD", TechnicalConnectionId = 80 };
        db.Add(connector);
        if (roleTarget) db.Add(new TechnicalRole { Id = 40, ConnectorId = connector.Id });
        else db.Add(new TechnicalPermission { Id = 30, ConnectorId = connector.Id,
            BusinessApplicationId = 90, TechnicalAccessResourceId = 100 });
        await db.SaveChangesAsync();
        var service = new TechnicalAccessAssignmentStateService(db);
        var capture = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector, "Connector:AD_NOVA", "Captura", evidenceReference: "captura");
        var query = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector, connector.PublicId.ToString("D"), "Consulta", evidenceReference: "consulta");
        var original = captureAfterQuery ? query : capture;
        var replacement = captureAfterQuery ? capture : query;
        var justification = TechnicalAccessAssignmentSourceContext.Justification(
            TechnicalAccessAssignmentSourceTypes.Manual, "aprobacion", "Acceso esperado");
        var startedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        if (roleTarget)
        {
            await service.RecordVerifiedRoleStateAsync(10, 20, 40, true, [justification], "verificacion");
            await service.RecordObservedRoleStateAsync(10, 40, true, original);
            await db.SaveChangesAsync();
            await service.RecordObservedRoleStateAsync(10, 40, false, replacement,
                observationStartedAt: staleQuery ? startedAt : null);
            await db.SaveChangesAsync();
            var assignment = await db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().SingleAsync();
            Assert.Equal(staleQuery ? TechnicalAccessAssignmentStates.Present : TechnicalAccessAssignmentStates.Absent, assignment.ObservedState);
            Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.DesiredState);
            var sources = await db.AccountTechnicalRoleAssignmentSources.IgnoreQueryFilters().ToArrayAsync();
            Assert.Single(sources.Where(x => x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification && x.ClosedAt == null));
            Assert.Equal(!staleQuery, sources.Single(x => x.SourceReference == original.SourceReference).ClosedAt.HasValue);
        }
        else
        {
            await service.RecordVerifiedPermissionStateAsync(10, 20, 30, true, [justification], "verificacion");
            await service.RecordObservedPermissionStateAsync(10, 30, true, original);
            await db.SaveChangesAsync();
            await service.RecordObservedPermissionStateAsync(10, 30, false, replacement,
                observationStartedAt: staleQuery ? startedAt : null);
            await db.SaveChangesAsync();
            var assignment = await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().SingleAsync();
            Assert.Equal(staleQuery ? TechnicalAccessAssignmentStates.Present : TechnicalAccessAssignmentStates.Absent, assignment.ObservedState);
            Assert.Equal(TechnicalAccessAssignmentStates.Present, assignment.DesiredState);
            var sources = await db.AccountTechnicalPermissionAssignmentSources.IgnoreQueryFilters().ToArrayAsync();
            Assert.Single(sources.Where(x => x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification && x.ClosedAt == null));
            Assert.Equal(!staleQuery, sources.Single(x => x.SourceReference == original.SourceReference).ClosedAt.HasValue);
        }
    }

    private static SataxisDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"technical-assignment-sources-{Guid.NewGuid():N}")
            .Options;
        return new SataxisDbContext(options);
    }

    private static void AssertSourceForeignKey<TSource, TAssignment>(
        SataxisDbContext db,
        string propertyName
    )
    {
        var entityType = db.Model.FindEntityType(typeof(TSource));
        Assert.NotNull(entityType);
        var foreignKey = Assert.Single(entityType!.GetForeignKeys().Where(x =>
            x.PrincipalEntityType.ClrType == typeof(TAssignment)
            && x.Properties.Select(property => property.Name).SequenceEqual([propertyName])));
        Assert.True(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
    }

    private static void AssertUnfilteredRecipientIndex<TAssignment>(SataxisDbContext db)
    {
        var entityType = db.Model.FindEntityType(typeof(TAssignment));
        Assert.NotNull(entityType);
        var index = Assert.Single(entityType!.GetIndexes().Where(x =>
            x.Properties.Select(property => property.Name)
                .SequenceEqual([nameof(AccountTechnicalRoleAssignment.ApplicationConnectorAccountRecipientId)])));
        Assert.Null(index.GetFilter());
    }

    private static void AssertAssignmentIdentity<TAssignment>(
        SataxisDbContext db,
        string accountPropertyName,
        string targetPropertyName
    )
    {
        var entityType = db.Model.FindEntityType(typeof(TAssignment));
        Assert.NotNull(entityType);
        var index = Assert.Single(entityType!.GetIndexes().Where(x =>
            x.Properties.Select(property => property.Name)
                .SequenceEqual([accountPropertyName, targetPropertyName])));
        Assert.True(index.IsUnique);
        Assert.Null(index.GetFilter());
        Assert.True(entityType.FindProperty(nameof(AccountTechnicalRoleAssignment.RowVersion))!.IsConcurrencyToken);
    }

    private static void AssertOpenSourceIdentity<TSource>(
        SataxisDbContext db,
        string assignmentPropertyName
    )
    {
        var entityType = db.Model.FindEntityType(typeof(TSource));
        Assert.NotNull(entityType);
        var index = Assert.Single(entityType!.GetIndexes().Where(x =>
            x.Properties.Select(property => property.Name).SequenceEqual([
                assignmentPropertyName,
                nameof(AccountTechnicalRoleAssignmentSource.SourceCategory),
                nameof(AccountTechnicalRoleAssignmentSource.SourceType),
                nameof(AccountTechnicalRoleAssignmentSource.SourceReference),
                nameof(AccountTechnicalRoleAssignmentSource.SourceRouteKey)
            ])));
        Assert.True(index.IsUnique);
        Assert.Equal("[IsDeleted] = 0 AND [ClosedAt] IS NULL", index.GetFilter());
        Assert.True(entityType.FindProperty(nameof(AccountTechnicalRoleAssignment.RowVersion))!.IsConcurrencyToken);
    }
}
