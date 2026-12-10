using System.Data;
using System.Diagnostics;
using System.Text.Json;
using SATAxis.Application.Access;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false, false)] [InlineData(false, true, false)]
    [InlineData(true, false, false)] [InlineData(true, true, false)]
    [InlineData(false, false, true)] [InlineData(false, true, true)]
    [InlineData(true, false, true)] [InlineData(true, true, true)]
    public async Task PublishedMatrixExpirationKeepsItsReceiptWhenReconciliationRunsFirst(bool role, bool reconcileFirst, bool pendingVersion)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role); await using var db = fixture.CreateContext();
        if (role)
        {
            (await db.TechnicalRoles.SingleAsync(x => x.Id == seed.AccessId)).DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly;
            db.Add(new TechnicalRoleOperation { TechnicalRoleId = seed.AccessId, OperationType = "Query",
                ConfigurationSource = TechnicalRoleOperationConfigurationSources.Override, ExecutionMode = "Automatic" });
            await db.SaveChangesAsync();
        }
        var person = new Person { FirstName = "Persona", LastName = "Matriz vigente" };
        var group = new MatrixGroup { Code = "MATRIZ-FECHAS", Name = "Matriz de fechas" }; db.AddRange(person, group); await db.SaveChangesAsync();
        (await db.Accounts.SingleAsync(x => x.Id == seed.AccountId)).PersonId = person.Id;
        (await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).PersonId = person.Id;
        var application = await db.BusinessApplications.SingleAsync(); var connector = await db.Connectors.SingleAsync();
        var connection = await db.TechnicalConnections.SingleAsync();
        var link = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        var accountConnection = new AccountTechnicalConnection { AccountId = seed.AccountId,
            TechnicalConnectionId = connection.Id, ConnectorId = connector.Id };
        var matrix = new SecurityMatrix { Code = "FECHAS", Name = "Matriz publicada", MatrixGroupId = group.Id,
            Status = SecurityMatrixStatuses.Published };
        db.AddRange(link, accountConnection, matrix); await db.SaveChangesAsync();
        db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = link.Id,
            AccountTechnicalConnectionId = accountConnection.Id });
        var version = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 1, Status = SecurityMatrixVersionStatuses.Published };
        db.Add(version); await db.SaveChangesAsync(); matrix.CurrentVersionId = version.Id; matrix.PublishedVersionId = version.Id;
        var now = DateTimeOffset.UtcNow;
        var row = new SecurityMatrixRow { SecurityMatrixVersionId = version.Id, RowNumber = 1, PersonId = person.Id,
            AccountId = seed.AccountId, TechnicalRoleId = role ? seed.AccessId : null, TechnicalPermissionId = role ? null : seed.AccessId,
            ExpectedAccessType = "Required", ValidFrom = now.AddDays(-2), ValidTo = now.AddHours(1) };
        db.Add(row); await db.SaveChangesAsync();
        if (pendingVersion)
        {
            var draft = new SecurityMatrixVersion { SecurityMatrixId = matrix.Id, VersionNumber = 2, Status = SecurityMatrixVersionStatuses.PendingApproval };
            db.Add(draft); await db.SaveChangesAsync(); matrix.CurrentVersionId = draft.Id;
            matrix.Status = SecurityMatrixStatuses.PendingApproval; await db.SaveChangesAsync();
        }
        var reconciliation = new AccessReconciliationService(db, PartialUpdateSqlFixture.Audit(db));
        var request = new RunAccessReconciliationRequest(SecurityMatrixId: matrix.PublicId, SecurityMatrixVersionId: version.PublicId);
        await reconciliation.RunAsync(request);
        // Simular el transcurso del tiempo conservando el fin original en fila y fuente;
        // no ejecutar un cambio de fechas ni una operación física en una plataforma externa.
        var due = now.AddMinutes(-1); row.ValidTo = due;
        long sourceId;
        if (role)
        {
            var source = await db.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.SourceType == TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow);
            source.ValidUntil = due; source.CreatedAt = due.AddDays(-1); source.ValidFrom = source.CreatedAt; sourceId = source.Id;
        }
        else
        {
            var source = await db.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceType == TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow);
            source.ValidUntil = due; source.CreatedAt = due.AddDays(-1); source.ValidFrom = source.CreatedAt; sourceId = source.Id;
        }
        await db.SaveChangesAsync();
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), new ExecutionQueueService(db));
        var elapsed = Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            if (reconcileFirst) await reconciliation.RunAsync(request, ct);
            await new AccountTechnicalPermissionAssignmentExpirationService(db, recipients).DiscoverDueAsync(DateTimeOffset.UtcNow, ct);
            if (!reconcileFirst) await reconciliation.RunAsync(request, ct);
            await using var progress = fixture.CreateContext(); progress.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)); var worker = new ExecutionQueueService(progress);
            await worker.HeartbeatByInternalIdAsync(seed.QueueId, "worker-prueba", TimeSpan.FromMinutes(5), timeout.Token);
            Assert.NotNull(await worker.UpdateOwnedProgressByInternalIdAsync(seed.QueueId, "worker-prueba", TimeSpan.FromMinutes(5),
                new(67, 0, 1, "Matriz y vencimiento todavía sin commit", "matriz"), timeout.Token)); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        _scheduledOutput.WriteLine($"Matriz rol={role}, conciliación previa={reconcileFirst}, versión pendiente={pendingVersion}, con heartbeat/progreso antes del commit: {elapsed.ElapsedMilliseconds} ms.");
        var receipt = await db.ExecutionQueueItems.SingleAsync(x => x.RequestSource == TechnicalAccessExpirationRegistration.Source);
        var scope = PolicyAccessReconciliationCheckpoint.Read(receipt.ResultJson)!.PersonScopes[person.Id];
        Assert.Equal(new[] { seed.AccessId }, role ? scope.TechnicalRoleIds : scope.TechnicalPermissionIds);
        using var proof = JsonDocument.Parse(receipt.PayloadJson);
        Assert.Equal(new[] { sourceId }, proof.RootElement.GetProperty(role ? "roleSourceIds" : "permissionSourceIds").Deserialize<long[]>());
        await SeedTemporalAccessPolicyAsync(db, seed);
        Assert.Equal(1, (await ResolveTemporalAccessPolicyAsync(db, seed, person.Id, receipt.Id)).RequiredApprovalCount);
        Assert.Equal(version.Id, (await db.SecurityMatrices.AsNoTracking().SingleAsync()).PublishedVersionId);
        Assert.Equal(pendingVersion ? SecurityMatrixStatuses.PendingApproval : SecurityMatrixStatuses.Published,
            (await db.SecurityMatrices.AsNoTracking().SingleAsync()).Status);
        await new AccountTechnicalPermissionAssignmentExpirationService(db, recipients).DiscoverDueAsync(DateTimeOffset.UtcNow);
        Assert.Single(await db.ExecutionQueueItems.Where(x => x.RequestSource == TechnicalAccessExpirationRegistration.Source).ToArrayAsync());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public async Task RepeatedTechnicalSourceExpiryKeepsItsClockReceiptWithoutAuthorizingARetroactiveChange(bool role, bool retroactive)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false); await using var db = fixture.CreateContext();
        var person = new Person { FirstName = "Persona", LastName = "Calendario técnico" }; db.Add(person); await db.SaveChangesAsync();
        (await db.Accounts.SingleAsync(x => x.Id == seed.AccountId)).PersonId = person.Id;
        var now = DateTimeOffset.UtcNow; var future = now.AddHours(1); var due = now.AddMinutes(-1);
        var context = TechnicalAccessAssignmentSourceContext.Justification("ProgramacionDePrueba", "original", "Fuente con fin autorizado", validUntil: future);
        var state = new TechnicalAccessAssignmentStateService(db);
        async Task Record(TechnicalAccessAssignmentSourceContext source)
        {
            if (role) await state.RecordVerifiedRoleStateAsync(seed.AccountId, null, seed.AccessId, true, [source], "observación de prueba");
            else await state.RecordVerifiedPermissionStateAsync(seed.AccountId, null, seed.AccessId, true, [source], "observación de prueba");
            await db.SaveChangesAsync();
        }
        await Record(context);
        if (!retroactive)
        {
            if (role) { var source = await db.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.SourceType == context.SourceType); source.ValidUntil = due; source.CreatedAt = due.AddDays(-1); source.ValidFrom = source.CreatedAt; }
            else { var source = await db.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceType == context.SourceType); source.ValidUntil = due; source.CreatedAt = due.AddDays(-1); source.ValidFrom = source.CreatedAt; }
            await db.SaveChangesAsync();
        }
        await Record(context with { ValidUntil = due });
        var scopes = await state.ExpireDueJustificationsAsync(DateTimeOffset.UtcNow, 100);
        if (retroactive)
        {
            Assert.Empty(scopes);
            if (role) Assert.Equal(future, (await db.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.SourceType == context.SourceType)).ValidUntil);
            else Assert.Equal(future, (await db.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceType == context.SourceType)).ValidUntil);
        }
        else
        {
            var scope = Assert.Single(scopes).Value;
            var receipt = await TechnicalAccessExpirationRegistration.RecordAsync(db, person.Id, seed.AccountId, scope, DateTimeOffset.UtcNow, default);
            await db.SaveChangesAsync();
            await SeedTemporalAccessPolicyAsync(db, seed);
            Assert.Equal(1, (await ResolveTemporalAccessPolicyAsync(db, seed, person.Id, receipt.Id)).RequiredApprovalCount);
            Assert.Empty(await state.ExpireDueJustificationsAsync(DateTimeOffset.UtcNow, 100));
        }
    }
}
