using System.Data;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.TestData;
using SATAxis.Application.TestData.Sets.Default;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataSetsSqlTests
{
    [Fact]
    public async Task CatalogAndRequestsUseCanonicalIdentifiersAndNeverFallbackFromUnknownSets()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SetupAsync(fixture);
        await fixture.StartAsync(provider => new EnterpriseConfigurationController(null!, Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var definitions = await fixture.Client.GetFromJsonAsync<TestDataSetDefinition[]>("/api/configuration/demo/sets");
        Assert.Equal(new[] { "default", "DEMO" }, definitions!.Select(definition => definition.Identifier));
        Assert.Equal(HttpStatusCode.Accepted, await fixture.SendAsync(HttpMethod.Post, "/api/configuration/demo/load", "{\"setIdentifier\":\"\"}"));
        var firstResponse = await fixture.Client.PostAsJsonAsync("/api/configuration/demo/load", new { setIdentifier = " DEFAULT " });
        Assert.Equal(HttpStatusCode.Accepted, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, "/api/configuration/demo/load", "{\"setIdentifier\":\"../../otro\"}"));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, "/api/configuration/demo/load", "{\"setIdentifier\":\"DEMO\"}"));
        await using var read = fixture.CreateContext();
        var job = Assert.Single(await read.ExecutionQueueItems.AsNoTracking().ToListAsync());
        Assert.Equal("default", QueuePayload.Parse(job.PayloadJson).GetString("setIdentifier", string.Empty));
        Assert.Empty(await read.Persons.ToListAsync());
    }

    [Fact]
    public async Task WorkerRunsSelectedSetWithItsOwnCompletenessContractAndRealProgressAuthority()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SetupAsync(fixture);
        long jobId;
        await using (var request = fixture.CreateContext())
        {
            var response = await Service(request).RequestLoadAsync("Carga de otro set", setIdentifier: " demo ");
            Assert.Equal("DEMO", response.SetIdentifier);
            jobId = (await request.ExecutionQueueItems.SingleAsync()).Id;
        }
        var services = new ServiceCollection();
        services.AddSingleton(fixture.Options);
        services.AddScoped<SataxisDbContext>();
        services.AddScoped<IExecutionQueueService>(provider => new ExecutionQueueService(provider.GetRequiredService<SataxisDbContext>()));
        using var provider = services.BuildServiceProvider();
        await using var db = fixture.CreateContext();
        var queue = new ExecutionQueueService(db);
        var claimed = await queue.ClaimNextAsync("set-worker", TimeSpan.FromMinutes(10));
        Assert.NotNull(claimed);
        await using var runtime = new ExecutionQueueJobRuntime(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExecutionQueueJobRuntime>.Instance, jobId, "set-worker", TimeSpan.FromMinutes(10), 4, 1, CancellationToken.None);
        var handler = new TestDataQueueJobHandler(Service(db), new ReadyDatabase());
        var context = new ExecutionQueueJobContext(claimed!, QueuePayload.Parse(claimed!.PayloadJson), runtime);
        var result = Assert.IsType<DemoDataStatusDto>(await handler.HandleAsync(context, CancellationToken.None));
        Assert.Equal("DEMO", result.SetIdentifier);
        Assert.True(result.IsLoaded);
        Assert.Equal(1, result.People); // El default de la fixture espera 2; no puede usarse para este set.
        // El host confirma la tarea después del handler; ese cierre establece el 100 %.
        await queue.CompleteOwnedByInternalIdAsync(jobId, "set-worker", new(true, System.Text.Json.JsonSerializer.Serialize(result)));
        await using var read = fixture.CreateContext();
        var person = Assert.Single(await read.Persons.ToListAsync());
        Assert.Equal("SET-FIXTURE-DEMO", person.EmployeeNumber);
        Assert.Equal(TestDataPublicIds.ForSet<Person>("DEMO", "persona"), person.PublicId);
        Assert.Equal("DEMO", (await read.SystemParameters.SingleAsync(parameter => parameter.Key == "TestDataSetIdentifier")).Value);
        Assert.Equal(100, (await read.ExecutionQueueItems.SingleAsync()).ProgressPercent);
    }

    [Fact]
    public async Task PartialLoadBlocksOtherSetsAndExplicitRemovalAllowsSwitchWithoutTouchingUnrelatedRows()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SetupAsync(fixture);
        await using var db = fixture.CreateContext();
        db.Persons.Add(new Person { EmployeeNumber = "AJENA", FirstName = "Ajena", LastName = "Conservada", EmploymentStatus = "Active" });
        await db.SaveChangesAsync();
        var defaultSet = new MinimalTestDataSet(db, DefaultDefinition()) { FailAfterInsert = true };
        var other = new MinimalTestDataSet(db, TestDataSetCatalogTests.Definition("DEMO"));
        var service = new DemoDataService(db, new ExecutionQueueService(db), [defaultSet, other]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.LoadAsync("Fallo parcial"));
        var partial = await service.GetStatusAsync();
        Assert.False(partial.IsLoaded);
        Assert.True(partial.HasManagedRecords);
        Assert.Equal("default", partial.SetIdentifier);
        await Assert.ThrowsAsync<TestDataSetConflictException>(() => service.LoadAsync("No mezclar", setIdentifier: "DEMO"));
        await Assert.ThrowsAsync<TestDataSetConflictException>(() => service.RemoveAsync("No retirar otro", setIdentifier: "DEMO"));
        Assert.Equal(0, other.LoadCalls);
        await service.RemoveAsync("Retirar parcial");
        var loaded = await service.LoadAsync("Carga después del retiro", setIdentifier: "DEMO");
        Assert.True(loaded.IsLoaded);
        var publicId = (await db.Persons.SingleAsync(person => person.EmployeeNumber == "SET-FIXTURE-DEMO")).PublicId;
        await service.LoadAsync("Idempotencia", setIdentifier: "DEMO");
        Assert.Equal(publicId, (await db.Persons.SingleAsync(person => person.EmployeeNumber == "SET-FIXTURE-DEMO")).PublicId);
        await Assert.ThrowsAsync<TestDataSetConflictException>(() => service.DeactivateAsync("Default incorrecto"));
        await service.DeactivateAsync("Desactivar DEMO", setIdentifier: "DEMO");
        Assert.False((await service.GetStatusAsync()).IsActive);
        await service.ActivateAsync("Activar DEMO", setIdentifier: "DEMO");
        Assert.True((await service.GetStatusAsync()).IsActive);
        Assert.True(await db.Persons.AnyAsync(person => person.EmployeeNumber == "AJENA" && person.EmploymentStatus == "Active"));
        Assert.Equal(2, await db.Persons.CountAsync());
        await service.RemoveAsync("Retirar DEMO", setIdentifier: "DEMO");
        await service.ActivateAsync("Activar un set vacío también puede cargarlo", setIdentifier: "DEMO");
        Assert.Equal("DEMO", (await service.GetStatusAsync()).SetIdentifier);
        Assert.True((await service.GetStatusAsync()).IsLoaded);
        await Assert.ThrowsAsync<TestDataSetConflictException>(() => service.LoadAsync("No reemplazar la activación de DEMO por default"));
        Assert.True(await db.Persons.AnyAsync(person => person.EmployeeNumber == "AJENA"));
    }

    [Fact]
    public async Task ConcurrentRequestsAdmitOneDestinationAndRollbackLeavesNoQueuedOperation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SetupAsync(fixture);
        await fixture.StartAsync(provider => new EnterpriseConfigurationController(null!, Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var responses = await Task.WhenAll(fixture.Client.PostAsJsonAsync("/api/configuration/demo/load", new { setIdentifier = "default" }),
            fixture.Client.PostAsJsonAsync("/api/configuration/demo/load", new { setIdentifier = "DEMO" }));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Accepted);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await using (var read = fixture.CreateContext()) Assert.Single(await read.ExecutionQueueItems.ToListAsync());
        responses.ToList().ForEach(response => response.Dispose());
        await using var db = fixture.CreateContext();
        var job = await db.ExecutionQueueItems.SingleAsync();
        job.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await Service(db).RequestLoadAsync("Rollback", setIdentifier: "DEMO");
            Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
            await transaction.RollbackAsync();
        });
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.ExecutionQueueItems.ToListAsync());
        Assert.Empty(await verify.Persons.ToListAsync());
    }

    [Fact]
    public async Task PendingRequestReadDoesNotBlockOwnedProgressWhileItsTransactionRemainsOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SetupAsync(fixture);
        long jobId;
        await using (var request = fixture.CreateContext())
        {
            await Service(request).RequestLoadAsync("Reserva de prueba");
            var queue = new ExecutionQueueService(request);
            Assert.NotNull(await queue.ClaimNextAsync("set-heartbeat", TimeSpan.FromMinutes(10)));
            jobId = (await request.ExecutionQueueItems.SingleAsync()).Id;
        }
        await using var business = fixture.CreateContext();
        await business.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await business.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var pending = await Service(business).RequestLoadAsync("Solicitud repetida");
            Assert.Equal("Running", pending.OperationStatus);
            await using var operational = fixture.CreateContext();
            var service = new ExecutionQueueService(operational);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await service.HeartbeatByInternalIdAsync(jobId, "set-heartbeat", TimeSpan.FromMinutes(10), timeout.Token);
            await service.UpdateOwnedProgressByInternalIdAsync(jobId, "set-heartbeat", TimeSpan.FromMinutes(10),
                new UpdateExecutionQueueProgressRequest(20, 1, 4, "Progreso con transacción abierta"), timeout.Token);
            Assert.Equal(20, (await operational.ExecutionQueueItems.AsNoTracking().SingleAsync()).ProgressPercent);
            await transaction.RollbackAsync();
        });
    }

    private static DemoDataService Service(SataxisDbContext db)
        => new(db, new ExecutionQueueService(db), [new MinimalTestDataSet(db, DefaultDefinition()),
            new MinimalTestDataSet(db, TestDataSetCatalogTests.Definition("DEMO"))]);

    private static TestDataSetDefinition DefaultDefinition()
        => DefaultTestDataSetDefinition.Value with { ExpectedCounts = new(2, 0, 0, 0) };

    private static async Task SetupAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        foreach (var (key, value) in new[] { ("ExecutionQueueSettingsSchemaVersion", "1"),
            ("ExecutionQueue.InitialConfigurationCompleted", "true"), ("ExecutionQueueEnabledQueues", "imports"),
            ("ExecutionQueuePaused", "false"), ("ExecutionQueueWorkerThreads", "4"), ("ExecutionQueuePollingSeconds", "1"),
            ("ExecutionQueueLockMinutes", "10"), ("ExecutionQueue.Queue.imports.MaxConcurrency", "1") })
            db.SystemParameters.Add(new SystemParameter { Key = key, Value = value });
        await db.SaveChangesAsync();
    }

    private sealed class ReadyDatabase : IRuntimeDatabaseReadinessService
    {
        public Task ValidateWorkerStartupAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ValidateTestDataAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
