using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Crear")]
    [InlineData("Descripcion")]
    [InlineData("Responsable")]
    [InlineData("Codigo")]
    [InlineData("Nombre")]
    [InlineData("Criticidad")]
    [InlineData("ResponsableTecnico")]
    [InlineData("Estado")]
    [InlineData("Frecuencia")]
    [InlineData("Procesos")]
    [InlineData("Conectores")]
    public async Task ClaimedApplicationPreparationSurvivesProgressFromAnotherConnection(string change)
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        foreach (var policy in await db.ActionGovernancePolicies.Where(x => x.EntityType == nameof(BusinessApplication)).ToArrayAsync())
            policy.ExecutionMode = ActionExecutionModes.Governed;
        await db.SaveChangesAsync();
        var requester = (await ActorsAsync(db)).Requester;
        var definition = Request(connector) with { Permissions = [], Roles = [] };
        Person? owner = null;
        if (change == "Crear")
            await GovernedDefinitions(db, requester).SaveAsync(null, definition);
        else
        {
            var initial = new BusinessApplication { Code = "APP", Name = "Original", Status = "Active", CertificationFrequency = "OnDemand" };
            db.Add(initial);
            await db.SaveChangesAsync();
            var app = (await Management(db, requester).GetAsync(initial.PublicId))!;
            var profile = PutBusinessApplicationRequest.From(app).ToSaveRequest();
            if (change is "Responsable" or "ResponsableTecnico")
            {
                owner = new Person { FirstName = "Ana", LastName = "Prueba" };
                db.Add(owner); await db.SaveChangesAsync();
                profile = change == "Responsable" ? profile with { FunctionalOwnerPersonId = owner.PublicId }
                    : profile with { TechnicalOwnerPersonId = owner.PublicId };
            }
            else if (change == "Procesos")
            {
                var process = new BusinessProcess { Code = "PROCESO", Name = "Proceso de prueba", Status = "Active" };
                db.Add(process); await db.SaveChangesAsync();
                profile = profile with { BusinessProcessIds = [process.PublicId] };
            }
            else profile = change switch
            {
                "Codigo" => profile with { Code = "APP-NUEVO" },
                "Nombre" => profile with { Name = "Nuevo nombre" },
                "Criticidad" => profile with { Criticality = "High" },
                "Estado" => profile with { Status = "Inactive" },
                "Frecuencia" => profile with { CertificationFrequency = "Monthly" },
                "Conectores" => profile with { ConnectorIds = [connector] },
                _ => profile with { Description = "Descripción autorizada" }
            };
            await GovernedDefinitions(db, requester).SaveAsync(app.PublicId,
                definition with { Application = profile, RowVersion = Convert.ToBase64String(app.RowVersion) });
        }
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Queued;
        task.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        const string worker = "Worker de concurrencia de Aplicación";
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync(worker, TimeSpan.FromMinutes(10));
        Assert.True(claimed is not null, System.Text.Json.JsonSerializer.Serialize(await db.ExecutionQueueItems.AsNoTracking()
            .Select(x => new { x.Id, x.Status, x.WaitingReasonCode, x.ProgressMessage }).ToArrayAsync()));
        Assert.NotNull(claimed);
        Assert.Equal(task.Id, claimed.Id);
        await using var runtime = fixture.CreateContext();
        var progress = new ExecutionQueueService(runtime);
        await progress.HeartbeatByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(10));
        await progress.UpdateOwnedProgressByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(10),
            new(5, 0, 0, "Inicializando ejecución batch"));

        var management = Management(db, requester);
        await management.PrepareModelPopulationAsync(task.Id);
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await new SoDActivationGuard(db).ExecuteAsync(task.Id, token => management.ApplyDefinitionModelAsync(task.Id, token), ct);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await progress.HeartbeatByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(10), deadline.Token);
            await progress.UpdateOwnedProgressByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(10),
                new(80, 1, 1, "Comprobando progreso durante la transacción"), deadline.Token);
        });
        var result = await management.ApplyDefinitionModelAsync(task.Id);
        var operational = await runtime.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == task.Id);
        await management.ValidateModelResultAsync(task.Id, result);
        Assert.Equal(80, operational.ProgressPercent);
        Assert.Equal(claimed.ResultJson, operational.ResultJson);
        Assert.NotNull(await ModelReconciliationCheckpointReader.ReadAsync(db, operational, default));
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        Assert.NotNull(snapshot.AppliedAt);
        Assert.NotNull(PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson));
        var applied = await runtime.BusinessApplications.AsNoTracking().SingleAsync();
        Assert.False(applied.CreationPending);
        if (change == "Descripcion") Assert.Equal("Descripción autorizada", applied.Description);
        if (owner is not null) Assert.Equal(owner.Id, change == "Responsable" ? applied.FunctionalOwnerPersonId : applied.TechnicalOwnerPersonId);
        if (change == "Codigo") Assert.Equal("APP-NUEVO", applied.Code);
        if (change == "Nombre") Assert.Equal("Nuevo nombre", applied.Name);
        if (change == "Criticidad") Assert.Equal("High", applied.Criticality);
        if (change == "Estado") Assert.Equal("Inactive", applied.Status);
        if (change == "Frecuencia") Assert.Equal("Monthly", applied.CertificationFrequency);
        if (change == "Procesos") Assert.Single(await runtime.BusinessApplicationBusinessProcesses.ToArrayAsync());
        if (change == "Conectores") Assert.Single(await runtime.BusinessApplicationConnectors.ToArrayAsync());
    }
}
