using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task ContextualRoleAndMatrixSourcesExpireWithoutAnotherApprovalAndKeepOtherCauses(bool matrix, bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false);
        await using var db = fixture.CreateContext();
        var person = new Person { FirstName = "Persona", LastName = "Vigencia formal" };
        db.Add(person); await db.SaveChangesAsync();
        var account = await db.Accounts.SingleAsync(x => x.Id == seed.AccountId);
        account.PersonId = person.Id;
        var end = DateTimeOffset.UtcNow.AddDays(1);
        var state = new TechnicalAccessAssignmentStateService(db);
        IReadOnlyCollection<TechnicalAccessAssignmentSourceContext> sources;
        if (matrix)
        {
            var group = new MatrixGroup { Code = "VIGENCIA", Name = "Grupo" }; db.Add(group); await db.SaveChangesAsync();
            var definition = new SecurityMatrix { MatrixGroupId = group.Id, Code = "VIGENCIA", Name = "Matriz", Status = SecurityMatrixStatuses.Published };
            db.Add(definition); await db.SaveChangesAsync();
            var version = new SecurityMatrixVersion { SecurityMatrixId = definition.Id, VersionNumber = 1, Status = SecurityMatrixVersionStatuses.Published };
            db.Add(version); await db.SaveChangesAsync(); definition.PublishedVersionId = version.Id;
            var row = new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1, PersonId = person.Id,
                AccountId = account.Id, TechnicalRoleId = role ? seed.AccessId : null, TechnicalPermissionId = role ? null : seed.AccessId,
                ExpectedAccessType = "Required", ValidFrom = end.AddDays(-2), ValidTo = end };
            db.Add(row);
            var connector = await db.Connectors.SingleAsync();
            var app = await db.BusinessApplications.SingleAsync();
            var applicationConnector = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
            var accountConnection = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
            db.AddRange(applicationConnector, accountConnection); await db.SaveChangesAsync();
            db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                BusinessApplicationConnectorId = applicationConnector.Id, AccountTechnicalConnectionId = accountConnection.Id });
            if (role) (await db.TechnicalRoles.SingleAsync(x => x.Id == seed.AccessId)).DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly;
            var run = new AccessReconciliationRun { RunNumber = "REC-VIGENCIA", Status = "Running" }; db.Add(run); await db.SaveChangesAsync();
            await new AccessReconciliationEngine(db).ExecuteAsync(run, definition.Id, version.Id, null, default);
            Assert.Contains(await db.AccessReconciliationResults.ToArrayAsync(), x => x.SecurityMatrixRowId == row.Id && x.ResultType == "Match");
            sources = [TechnicalAccessAssignmentSourceContext.Justification(TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow,
                row.Id.ToString(), "Fila autorizada", validUntil: end)];
        }
        else
        {
            var unitType = new OrganizationUnitType { Code = "TIPO", Name = "Tipo" };
            var position = new Position { Code = "POS", Name = "Posición" };
            var labor = new LaborRole { Code = "ROL", Name = "Rol contextual" }; db.AddRange(unitType, position, labor); await db.SaveChangesAsync();
            var unit = new OrganizationUnit { Code = "UNIDAD", Name = "Unidad", OrganizationUnitTypeId = unitType.Id }; db.Add(unit); await db.SaveChangesAsync();
            var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id }; db.Add(pair); await db.SaveChangesAsync();
            db.AddRange(new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id, ValidFrom = end.AddDays(-3) },
                new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = labor.Id, ValidFrom = end.AddDays(-2), ValidTo = end });
            if (role) db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = seed.AccessId });
            else db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = seed.AccessId });
            await db.SaveChangesAsync();
            var calculation = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow);
            var access = Assert.Single((role ? calculation!.Roles : calculation!.Permissions).Where(x => x.AccessId == seed.AccessId));
            var origin = Assert.Single(access.ExpectedOrigins);
            Assert.Equal("FormalContextualRole", origin.SourceType); Assert.Equal(end, origin.ValidTo);
            sources = TechnicalAccessAssignmentSourceMapper.FromEffectiveOrigins(access.ExpectedOrigins);
            if (role) await state.SynchronizeRoleJustificationsAsync(account.Id, null, seed.AccessId, sources, "Recalcular");
            else await state.SynchronizePermissionJustificationsAsync(account.Id, null, seed.AccessId, sources, "Recalcular");
            await db.SaveChangesAsync();
            // La consulta a la fecha exacta no conserva este origen ni lo reactiva por el acceso observado.
            var atEnd = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, end);
            Assert.DoesNotContain(role ? atEnd!.Roles : atEnd!.Permissions,
                x => x.AccessId == seed.AccessId && x.ExpectedOrigins.Any(o => o.SourceType == "FormalContextualRole"));
        }
        // La fuente ya estaba autorizada antes de su fin. Se adelanta el reloj persistido del escenario,
        // sin esperar un día ni ejecutar comandos sobre una plataforma externa.
        var due = DateTimeOffset.UtcNow.AddMinutes(-1);
        if (role)
        {
            var source = await db.AccountTechnicalRoleAssignmentSources.SingleAsync();
            Assert.Equal(end, source.ValidUntil); source.ValidUntil = due; source.CreatedAt = due.AddDays(-1); source.ValidFrom = due.AddDays(-1);
        }
        else
        {
            var source = await db.AccountTechnicalPermissionAssignmentSources.SingleAsync();
            Assert.Equal(end, source.ValidUntil); source.ValidUntil = due; source.CreatedAt = due.AddDays(-1); source.ValidFrom = due.AddDays(-1);
        }
        await db.SaveChangesAsync();
        var scopes = await state.ExpireDueJustificationsAsync(DateTimeOffset.UtcNow, 100);
        var scope = Assert.Single(scopes).Value;
        var originTask = await TechnicalAccessExpirationRegistration.RecordAsync(db, person.Id, account.Id, scope, DateTimeOffset.UtcNow, default);
        var policy = await SeedTemporalAccessPolicyAsync(db, seed);
        Assert.Equal(1, (await ResolveTemporalAccessPolicyAsync(db, seed, person.Id, originTask.Id)).RequiredApprovalCount);
        Assert.Equal(policy.PolicyIds, (await ResolveTemporalAccessPolicyAsync(db, seed, person.Id, originTask.Id, operation: "Grant")).PolicyIds);
        Assert.Empty(await state.ExpireDueJustificationsAsync(DateTimeOffset.UtcNow, 100));
        Assert.Equal(TechnicalAccessAssignmentStates.Present, await ObservedAsync(db, seed));
        Assert.Equal("Active", account.Status);
        var unrelated = await db.AccountTechnicalPermissionAssignments.SingleAsync(x => x.Id == seed.UnrelatedAssignmentId);
        Assert.Equal(seed.UnrelatedVersion, unrelated.RowVersion);
        var permanent = TechnicalAccessAssignmentSourceContext.Justification(TechnicalAccessAssignmentSourceTypes.Manual, "otra-causa", "Causa permanente");
        if (role) await state.SynchronizeRoleJustificationsAsync(account.Id, null, seed.AccessId, [permanent], "Otra fuente");
        else await state.SynchronizePermissionJustificationsAsync(account.Id, null, seed.AccessId, [permanent], "Otra fuente");
        await db.SaveChangesAsync();
        var decision = role ? await state.EvaluateRoleRevocationAsync(account.Id, seed.AccessId, sources)
            : await state.EvaluatePermissionRevocationAsync(account.Id, seed.AccessId, sources);
        Assert.False(decision.PhysicalRevokeRequired);
        Assert.Equal(1, decision.OtherActiveJustificationCount);
    }

    [Fact]
    public async Task MatrixValidityUsesExactExclusiveEndInSql()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var group = new MatrixGroup { Code = "LIMITE", Name = "Grupo" }; db.Add(group); await db.SaveChangesAsync();
        var matrix = new SecurityMatrix { MatrixGroupId = group.Id, Code = "LIMITE", Name = "Matriz" }; db.Add(matrix); await db.SaveChangesAsync();
        var version = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 1 }; db.Add(version); await db.SaveChangesAsync();
        var start = DateTimeOffset.Parse("2026-11-01T10:00:00Z"); var end = start.AddHours(1);
        var finite = new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1, ValidFrom = start, ValidTo = end };
        db.AddRange(finite, new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 2 },
            new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 3, Status = "Inactive" },
            new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 4, IsDeleted = true });
        await db.SaveChangesAsync();
        foreach (var at in new[] { start.AddTicks(-1), start, end.AddTicks(-1), end, end.AddTicks(1) })
        {
            var rows = await db.SecurityMatrixRows.IgnoreQueryFilters().OperationallyEffectiveAt(at).OrderBy(x => x.RowNumber).Select(x => x.RowNumber).ToArrayAsync();
            Assert.Equal(at >= start && at < end ? new[] { 1, 2 } : new[] { 2 }, rows);
        }
    }

    [Fact]
    public async Task ScheduledSoDRuleAppliesItsPeriodWithoutApprovalAndPreservesExpiredHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await using var db = fixture.CreateContext();
        var person = new Person { FirstName = "Persona", LastName = "SoD" }; db.Add(person); await db.SaveChangesAsync();
        var account = await db.Accounts.SingleAsync(); account.PersonId = person.Id;
        var second = await db.AccountTechnicalPermissionAssignments.SingleAsync(x => x.Id == seed.UnrelatedAssignmentId);
        var rule = new SoDRule { Code = "PROGRAMADA", Name = "Regla programada", Status = "Active",
            FirstTechnicalPermissionId = seed.AccessId, SecondTechnicalPermissionId = second.TechnicalPermissionId,
            IncompatibilityType = "MutuallyExclusivePermissions", ValidFrom = DateTimeOffset.UtcNow.AddDays(1),
            ValidTo = DateTimeOffset.UtcNow.AddDays(2) };
        db.Add(rule); await db.SaveChangesAsync();
        var service = new SoDService(db); var guard = new SoDActivationGuard(db);
        Assert.Equal(0, (await service.RunScanAsync(new())).RulesEvaluated);
        await guard.EnsureAccountActivationAllowedAsync(person.Id, account.Id, [], [seed.AccessId, second.TechnicalPermissionId]);
        // Se simula el paso del tiempo sobre una definición que ya es efectiva, sin enviar otra edición al producto.
        rule.ValidFrom = DateTimeOffset.UtcNow.AddDays(-1); await db.SaveChangesAsync();
        Assert.Equal(1, (await service.RunScanAsync(new())).ViolationsCreated);
        var conflict = await Assert.ThrowsAsync<SATAxis.Application.Abstractions.SataxisExecutionException>(() =>
            guard.EnsureAccountActivationAllowedAsync(person.Id, account.Id, [], [seed.AccessId, second.TechnicalPermissionId]));
        Assert.Equal("SOD_ACTIVATION_CONFLICT", conflict.ErrorCode);
        var violation = await db.SoDViolations.AsNoTracking().SingleAsync();
        var deviation = await db.AccessDeviations.AsNoTracking().SingleAsync();
        rule.ValidTo = DateTimeOffset.UtcNow.AddMinutes(-1); await db.SaveChangesAsync();
        Assert.Equal(0, (await service.RunScanAsync(new())).RulesEvaluated);
        await guard.EnsureAccountActivationAllowedAsync(person.Id, account.Id, [], [seed.AccessId, second.TechnicalPermissionId]);
        Assert.Equal(violation.RowVersion, (await db.SoDViolations.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal(deviation.RowVersion, (await db.AccessDeviations.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(TechnicalAccessAssignmentStates.Present, await ObservedAsync(db, seed));
    }
}
