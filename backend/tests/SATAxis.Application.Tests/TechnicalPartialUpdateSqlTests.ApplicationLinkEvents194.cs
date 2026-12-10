using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ApplicationLinkEvents194KeepOneFinalForAddIdentifierAndRemoval(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(BusinessApplication));
        if (governed)
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(BusinessApplication)).ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        var platform = await setup.TechnicalPlatforms.SingleAsync();
        var connection = new TechnicalConnection { Code = "VINCULO194", Name = "Conexión sin destino físico", Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
        var app = new BusinessApplication { Code = "VINCULO194", Name = "Aplicación del vínculo", FunctionalOwnerPersonId = actors.Requester.PersonId,
            TechnicalOwnerPersonId = actors.Owner.PersonId };
        setup.AddRange(app, connection); await setup.SaveChangesAsync();
        var connector = new Connector { Code = "VINCULO194", Name = "Conector del vínculo", TechnicalConnectionId = connection.Id,
            TechnicalOwnerPersonId = actors.Owner.PersonId,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { new ConnectorAccessMechanismConfiguration {
                Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable", Schema = "dbo", Table = "Accesos",
                AccountColumn = "Usuario", AccessColumn = "Rol", ApplicationColumn = "Aplicacion", ApplicationIdentifierType = "Int32" } } }, Json) };
        setup.Add(connector); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var tasks = new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester));
        var audit = PartialUpdateSqlFixture.Audit(db); var population = new AccessImpactPopulationQuery(db);
        var management = new BusinessApplicationManagementService(db, audit, tasks, population);
        var definitions = new BusinessApplicationDefinitionService(db, management, new TechnicalAccessModelService(db,
            new TechnicalAccessCatalogService(db), audit, tasks, population), new TechnicalCatalogLifecycleService(db, audit, tasks, population));
        async Task Finish(int expected)
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == nameof(BusinessApplication) && x.EntityId == app.Id && x.FinishedAt == null);
            if (root is not null)
            {
                Assert.Equal(expected - 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == app.PublicId));
                root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                await management.PrepareModelPopulationAsync(root.Id);
                await new SoDActivationGuard(db).ExecuteAsync(root.Id, ct => management.ApplyDefinitionModelAsync(root.Id, ct));
                await management.ApplyDefinitionModelAsync(root.Id);
                await new ExecutionQueueService(db).CompleteByInternalIdAsync(root.Id, new(true));
            }
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == app.PublicId).ToArrayAsync();
            Assert.True(expected == facts.Length, JsonSerializer.Serialize(new { esperado = expected,
                avisos = facts.Select(x => new { x.SourceId, x.Title, x.Kind, x.ResourceId }),
                trabajos = await db.ExecutionQueueItems.Select(x => new { x.Id, x.PublicId, x.EntityType, x.OperationType, x.Status, x.FinishedAt, x.ResultJson }).ToArrayAsync(),
                comprobantes = await db.AccessChangeEntitySnapshots.Select(x => new { x.ExecutionQueueItemId, x.AppliedAt, x.ApplicationCheckpointJson }).ToArrayAsync()
            }, Json));
            foreach (var fact in facts)
            {
                Assert.Equal("ProcessResult", fact.Kind);
                Assert.Equal(new[] { actors.Requester.Id, actors.Owner.Id }.OrderBy(x => x), await db.UserNotifications
                    .Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
            }
            Assert.Equal(expected, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog"));
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        }
        Assert.NotNull(await management.CreateConnectorAsync(app.PublicId, new(connector.PublicId) { OperationReason = "Agregar destino de prueba" }));
        await Finish(1);
        async Task SaveIdentifier()
        {
            var current = (await management.GetAsync(app.PublicId))!;
            var link = await db.BusinessApplicationConnectors.AsNoTracking().SingleAsync(x => x.BusinessApplicationId == app.Id);
            await definitions.SaveAsync(app.PublicId, new(PutBusinessApplicationRequest.From(current).ToSaveRequest(),
                Convert.ToBase64String(current.RowVersion), [], [], "Identificación del destino", [connector.PublicId],
                [new(connector.PublicId, "101", Convert.ToBase64String(link.RowVersion))]));
        }
        await SaveIdentifier(); await Finish(2); await SaveIdentifier(); await Finish(2);
        var saved = (await management.GetAsync(app.PublicId))!;
        await definitions.SaveAsync(app.PublicId, new(PutBusinessApplicationRequest.From(saved).ToSaveRequest() with { ConnectorIds = [] },
            Convert.ToBase64String(saved.RowVersion), [], [], "Retirar el destino", [connector.PublicId]));
        await Finish(3);
        Assert.True(await db.BusinessApplicationConnectors.IgnoreQueryFilters().AnyAsync(x => x.BusinessApplicationId == app.Id && x.IsDeleted && x.ExternalApplicationIdentifier == "101"));
        Assert.True(await db.BusinessApplications.AnyAsync(x => x.Id == app.Id));
        Assert.True(await db.Connectors.AnyAsync(x => x.Id == connector.Id));
    }
}
