using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData("Position"), InlineData("Context"), InlineData("Unit"), InlineData("Relationship"), Trait("Category", "LiveConnector")]
    public async Task FormalSetReplacementPreservesRetiredRowsAndCreatesNewOnReaddition(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); var (requester, _) = await ActorsAsync(db); var actor = new Actor(requester);
        var tasks = new AccessChangeTaskApplicationService(db, actor); var audit = PartialUpdateSqlFixture.Audit(db);
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db), null!);
        var contextual = kind is "Context" or "Unit";
        var oldGeneral = await db.PositionLaborRoles.SingleAsync(); var oldContext = await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == seed.Pairs[0].Id);
        var oldId = contextual ? oldContext.Id : oldGeneral.Id;
        if (contextual) { oldContext.ValidFrom = DateTimeOffset.UtcNow.AddDays(-2); oldContext.ValidTo = DateTimeOffset.UtcNow.AddDays(30); await db.SaveChangesAsync(); }
        var from = oldContext.ValidFrom; var to = oldContext.ValidTo;
        async Task SaveSet(int roleIndex)
        {
            if (kind == "Position")
            {
                var models = Models(db, actor); var current = (await models.GetAsync(seed.Position.PublicId))!;
                await models.SaveAsync(seed.Position.PublicId, new(current.Code, current.Name, current.Description, current.Criticality,
                    current.Status, [seed.Roles[roleIndex].PublicId], current.RowVersion, "Reemplazar composición"));
            }
            else if (kind == "Context")
            {
                var pair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == seed.Pairs[0].Id);
                await new OrganizationUnitPositionLifecycleService(db, audit, tasks, relationships).SyncLaborRolesAsync(pair.PublicId,
                    new([seed.Roles[roleIndex].PublicId]) { RowVersion = pair.RowVersion });
            }
            else if (kind == "Unit")
            {
                var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
                await new OrganizationTreeAdministrationService(db, null!, tasks, audit).UpdateAsync("unit", unit.PublicId,
                    await FormalUnitRequestAsync(db, seed, [seed.Roles[roleIndex].PublicId]));
            }
            else if (roleIndex == 1) await relationships.DeletePositionLaborRoleByInternalIdAsync(oldId);
            else await relationships.SavePositionLaborRoleAsync(null, new(seed.Position.PublicId, seed.Roles[roleIndex].PublicId, "Active"));
            var task = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync(); await RunAsync(db, task);
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
            if (kind == "Position") await Models(db, actor).ApplyProposedModelByInternalTaskIdAsync(task.Id);
            else if (kind == "Context") await new OrganizationUnitPositionLifecycleService(db, audit, tasks, relationships)
                .ApplyLaborRoleChangeByInternalIdAsync(seed.Pairs[0].Id, snapshot.AfterJson, task.Id);
            else if (kind == "Unit") await new OrganizationTreeAdministrationService(db, null!, tasks, audit).ApplyModelByInternalTaskIdAsync(task.Id);
            else if (roleIndex == 1) await relationships.ApplyDeletePositionLaborRoleByInternalIdAsync(oldId, task.Id);
            else await relationships.ApplyPositionLaborRoleChangeByInternalIdAsync(task.EntityId!.Value, snapshot.AfterJson, task.Id);
            var continuation = System.Reflection.DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService,
                TemporaryPrimaryMovementSqlTests.LateRecipientContinuation>();
            ((TemporaryPrimaryMovementSqlTests.LateRecipientContinuation)continuation).Reevaluate = () => Task.CompletedTask;
            await new ExecutionQueueService(db, recipientAccess: () => continuation)
                .CompleteOwnedByInternalIdAsync(task.Id, "worker-posicion", new(true, "{}", ""));
            Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceId == task.PublicId
                && notice.Kind == "ProcessResult" && (notice.SourceType == "Model" || notice.SourceType == "Execution")));
            db.ChangeTracker.Clear();
        }
        await SaveSet(1);
        if (contextual)
        {
            var history = await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == oldId);
            Assert.True(history.IsDeleted); Assert.Equal(from, history.ValidFrom); Assert.Equal(to, history.ValidTo); Assert.Equal(seed.Roles[2].Id, history.LaborRoleId);
        }
        else if (kind == "Relationship")
        {
            Assert.False(await db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == oldId));
            // La baja individual conserva la fotografía completa; su contrato existente permite retirar la fila física.
            using var evidence = System.Text.Json.JsonDocument.Parse((await db.AccessChangeEntitySnapshots.SingleAsync()).BeforeJson);
            Assert.Equal(oldGeneral.PublicId, evidence.RootElement.GetProperty("PublicId").GetGuid());
            Assert.Equal(seed.Position.Id, evidence.RootElement.GetProperty("PositionId").GetInt64());
            Assert.Equal(seed.Roles[0].Id, evidence.RootElement.GetProperty("LaborRoleId").GetInt64());
            Assert.Equal("Active", evidence.RootElement.GetProperty("Status").GetString());
            Assert.Equal(8, Convert.FromBase64String(evidence.RootElement.GetProperty("RowVersion").GetString()!).Length);
        }
        else Assert.True((await db.PositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == oldId)).IsDeleted);
        await SaveSet(contextual ? 2 : 0);
        if (contextual)
        {
            var active = await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == seed.Pairs[0].Id);
            Assert.NotEqual(oldId, active.Id); Assert.Equal(seed.Roles[2].Id, active.LaborRoleId);
            Assert.True((await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == oldId)).IsDeleted);
        }
        else
        {
            var active = await db.PositionLaborRoles.SingleAsync(); Assert.NotEqual(oldId, active.Id); Assert.Equal(seed.Roles[0].Id, active.LaborRoleId);
            if (kind == "Relationship") Assert.False(await db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == oldId));
            else Assert.True((await db.PositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == oldId)).IsDeleted);
        }
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync()); Assert.Equal(2, await db.AccessChangeEntitySnapshots.CountAsync(x => x.AppliedAt != null));
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task FormalLinkInitialIndexesAllowHistoryAndRejectDuplicateCurrentRows(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        if (contextual)
        {
            var old = await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == seed.Pairs[0].Id); old.IsDeleted = true; await db.SaveChangesAsync();
            db.Add(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = seed.Pairs[0].Id, LaborRoleId = seed.Roles[2].Id }); await db.SaveChangesAsync();
            db.Add(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = seed.Pairs[0].Id, LaborRoleId = seed.Roles[2].Id });
        }
        else
        {
            var old = await db.PositionLaborRoles.SingleAsync(); old.IsDeleted = true; await db.SaveChangesAsync();
            db.Add(new PositionLaborRole { PositionId = seed.Position.Id, LaborRoleId = seed.Roles[0].Id }); await db.SaveChangesAsync();
            db.Add(new PositionLaborRole { PositionId = seed.Position.Id, LaborRoleId = seed.Roles[0].Id });
        }
        var failure = await Record.ExceptionAsync(() => db.SaveChangesAsync());
        Assert.NotNull(failure);
        if (failure is InvalidOperationException retryRequired)
        {
            Assert.Contains("reintentar la operación completa", retryRequired.Message, StringComparison.Ordinal);
            failure = retryRequired.InnerException;
        }
        var updateFailure = Assert.IsType<DbUpdateException>(failure);
        var sqlFailure = Assert.IsType<Microsoft.Data.SqlClient.SqlException>(updateFailure.InnerException);
        Assert.Contains(sqlFailure.Number, new[] { 2601, 2627 });
        Assert.Contains(contextual ? "IX_OrganizationUnitPositionLaborRole_OrganizationUnitPositionId_LaborRoleId"
            : "IX_PositionLaborRole_PositionId_LaborRoleId", sqlFailure.Message, StringComparison.Ordinal);
        await using var verification = fixture.CreateContext();
        Assert.Equal(1, contextual ? await verification.OrganizationUnitPositionLaborRoles.CountAsync(x => x.OrganizationUnitPositionId == seed.Pairs[0].Id)
            : await verification.PositionLaborRoles.CountAsync());
        Assert.Equal(2, contextual ? await verification.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().CountAsync(x => x.OrganizationUnitPositionId == seed.Pairs[0].Id)
            : await verification.PositionLaborRoles.IgnoreQueryFilters().CountAsync());
    }

    private static async Task<OrganizationTreeNodeCommand> FormalUnitRequestAsync(SataxisDbContext db, Seed seed, Guid[]? roles = null, string? status = null)
    {
        var unit = await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        var type = await db.OrganizationUnitTypes.AsNoTracking().SingleAsync(x => x.Id == unit.OrganizationUnitTypeId);
        var pair = await db.OrganizationUnitPositions.AsNoTracking().SingleAsync(x => x.Id == seed.Pairs[0].Id);
        var company = unit.CompanyId.HasValue ? await db.Companies.Where(x => x.Id == unit.CompanyId).Select(x => (Guid?)x.PublicId).SingleAsync() : null;
        return new(unit.Code, unit.Name, unit.Description, status ?? unit.Status, type.PublicId, null, company, null, unit.RowVersion,
            Positions: roles is null ? null : [new(seed.Position.PublicId, roles)], PositionVersions: roles is null ? null : [new(pair.PublicId, pair.RowVersion)]);
    }
}
