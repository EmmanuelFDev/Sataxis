using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.TestData;

namespace SATAxis.Infrastructure.Services;

/// <summary>Coordina sets registrados; cada implementación conserva su contenido y manifiesto.</summary>
public sealed partial class DemoDataService : IDemoDataService
{
    private const string ManagedSetParameter = "TestDataSetIdentifier";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] TestDataJobTypes = TestDataQueueJobTypes.All.ToArray();
    private static readonly string[] ActiveQueueStatuses = [ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Paused];
    private readonly SataxisDbContext _db;
    private readonly IExecutionQueueService _queue;
    private readonly TestDataSetCatalog _catalog;

    public DemoDataService(SataxisDbContext db, IExecutionQueueService queue, IEnumerable<ITestDataSet> sets)
    {
        _db = db;
        _queue = queue;
        _catalog = new(sets);
    }

    public IReadOnlyList<TestDataSetDefinition> GetSets() => _catalog.Definitions;
    public TestDataSetDefinition GetSetDefinition(string? setIdentifier = null) => _catalog.Resolve(setIdentifier).Definition;

    public async Task<DemoDataStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var lastOperation = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
            .Where(item => !item.IsDeleted && TestDataJobTypes.Contains(item.JobType))
            .OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id).FirstOrDefaultAsync(cancellationToken);
        var managedIdentifier = await ReadManagedIdentifierAsync(cancellationToken);
        var set = _catalog.Resolve(string.IsNullOrWhiteSpace(managedIdentifier)
            ? lastOperation is null ? null : ReadOperationIdentifier(lastOperation) : managedIdentifier);
        var status = WithDefinition(await set.GetStatusAsync(cancellationToken), set.Definition);
        if (!status.HasManagedRecords && lastOperation is not null && ActiveQueueStatuses.Contains(lastOperation.Status))
        {
            set = _catalog.Resolve(ReadOperationIdentifier(lastOperation));
            status = WithDefinition(await set.GetStatusAsync(cancellationToken), set.Definition);
        }
        return lastOperation is null ? status : await WithOperationalStatusAsync(status, lastOperation, cancellationToken);
    }

    public Task<DemoDataStatusDto> RequestLoadAsync(string? comment, CancellationToken cancellationToken = default, string? setIdentifier = null)
        => RequestOperationAsync(TestDataQueueJobTypes.Load, comment, setIdentifier, cancellationToken);
    public Task<DemoDataStatusDto> RequestActivateAsync(string? comment, CancellationToken cancellationToken = default, string? setIdentifier = null)
        => RequestOperationAsync(TestDataQueueJobTypes.Activate, comment, setIdentifier, cancellationToken);
    public Task<DemoDataStatusDto> RequestDeactivateAsync(string? comment, CancellationToken cancellationToken = default, string? setIdentifier = null)
        => RequestOperationAsync(TestDataQueueJobTypes.Deactivate, comment, setIdentifier, cancellationToken);
    public Task<DemoDataStatusDto> RequestRemoveAsync(string? comment, CancellationToken cancellationToken = default, string? setIdentifier = null)
        => RequestOperationAsync(TestDataQueueJobTypes.Remove, comment, setIdentifier, cancellationToken);

    private async Task<DemoDataStatusDto> RequestOperationAsync(string jobType, string? comment, string? identifier, CancellationToken cancellationToken)
    {
        var set = _catalog.Resolve(identifier);
        async Task RequestAsync(CancellationToken token)
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var active = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
                .Where(item => !item.IsDeleted && TestDataJobTypes.Contains(item.JobType)
                    && ActiveQueueStatuses.Contains(item.Status))
                .OrderByDescending(item => item.Id).FirstOrDefaultAsync(token);
            if (active is not null)
            {
                if (active.JobType == jobType && TestDataSetIdentifier.Equals(ReadOperationIdentifier(active), set.Definition.Identifier)) return;
                throw new TestDataSetConflictException("Ya existe otra operación de datos de prueba pendiente. Espere su finalización o resuélvala desde el Worker.");
            }
            await ValidateManagedSetAsync(set, token);
            var payload = new TestDataQueuePayload(string.Empty, set.Definition.Identifier);
            await _queue.EnqueueAsync(new EnqueueExecutionRequest(JobType: jobType, QueueName: ExecutionQueueNames.Imports,
                PayloadJson: JsonSerializer.Serialize(payload, JsonOptions), Priority: "High", PriorityWeight: 25,
                RequestSource: "Configuration", EntityType: "TestDataScenario", MaxAttempts: 2), token);
        }
        if (_db.Database.IsRelational())
            await SataxisEfTransaction.ExecuteAsync(_db, RequestAsync, cancellationToken, IsolationLevel.Serializable);
        else await RequestAsync(cancellationToken);
        // Estado/progreso independientes se consultan después del commit corto de registro.
        return await GetStatusAsync(cancellationToken);
    }

    public Task<DemoDataStatusDto> LoadAsync(string? comment, CancellationToken cancellationToken = default, string? setIdentifier = null)
        => LoadAsync(comment, NullTestDataProgressReporter.Instance, cancellationToken, setIdentifier);
    public Task<DemoDataStatusDto> ActivateAsync(string? comment, CancellationToken cancellationToken = default, string? setIdentifier = null)
        => ActivateAsync(comment, NullTestDataProgressReporter.Instance, cancellationToken, setIdentifier);
    public Task<DemoDataStatusDto> DeactivateAsync(string? comment, CancellationToken cancellationToken = default, string? setIdentifier = null)
        => DeactivateAsync(comment, NullTestDataProgressReporter.Instance, cancellationToken, setIdentifier);
    public Task<DemoDataStatusDto> RemoveAsync(string? comment, CancellationToken cancellationToken = default, string? setIdentifier = null)
        => RemoveAsync(comment, NullTestDataProgressReporter.Instance, cancellationToken, setIdentifier);

    public async Task<DemoDataStatusDto> LoadAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default, string? setIdentifier = null)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var set = _catalog.Resolve(setIdentifier);
        await ValidateManagedSetAsync(set, cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        await WriteManagedIdentifierAsync(set.Definition.Identifier, cancellationToken);
        return WithDefinition(await set.LoadAsync(comment, progress, cancellationToken), set.Definition);
    }

    public async Task<DemoDataStatusDto> ActivateAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default, string? setIdentifier = null)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var set = _catalog.Resolve(setIdentifier);
        await ValidateManagedSetAsync(set, cancellationToken);
        await progress.CheckpointAsync(cancellationToken);
        // La activación conserva el contrato existente: puede cargar un set todavía vacío.
        await WriteManagedIdentifierAsync(set.Definition.Identifier, cancellationToken);
        return WithDefinition(await set.ActivateAsync(comment, progress, cancellationToken), set.Definition);
    }

    public async Task<DemoDataStatusDto> DeactivateAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default, string? setIdentifier = null)
    {
        var set = _catalog.Resolve(setIdentifier);
        await ValidateManagedSetAsync(set, cancellationToken);
        return WithDefinition(await set.DeactivateAsync(comment, progress, cancellationToken), set.Definition);
    }

    public async Task<DemoDataStatusDto> RemoveAsync(string? comment, ITestDataProgressReporter progress, CancellationToken cancellationToken = default, string? setIdentifier = null)
    {
        var set = _catalog.Resolve(setIdentifier);
        await ValidateManagedSetAsync(set, cancellationToken);
        var result = await set.RemoveAsync(comment, progress, cancellationToken);
        await WriteManagedIdentifierAsync(string.Empty, cancellationToken);
        return WithDefinition(result, set.Definition);
    }

    private async Task ValidateManagedSetAsync(ITestDataSet requested, CancellationToken cancellationToken)
    {
        var owner = _catalog.Resolve(await ReadManagedIdentifierAsync(cancellationToken));
        if (TestDataSetIdentifier.Equals(owner.Definition.Identifier, requested.Definition.Identifier)) return;
        var owned = await owner.GetStatusAsync(cancellationToken);
        if (owned.IsLoaded || owned.HasManagedRecords)
            throw new TestDataSetConflictException($"El set «{owner.Definition.Name}» tiene registros administrados. Retírelo antes de operar sobre «{requested.Definition.Name}».");
    }

    private Task<string?> ReadManagedIdentifierAsync(CancellationToken cancellationToken)
        => _db.SystemParameters.AsNoTracking().Where(parameter => parameter.Key == ManagedSetParameter)
            .Select(parameter => parameter.Value).FirstOrDefaultAsync(cancellationToken);

    private async Task WriteManagedIdentifierAsync(string identifier, CancellationToken cancellationToken)
    {
        var parameter = await _db.SystemParameters.SingleOrDefaultAsync(parameter => parameter.Key == ManagedSetParameter, cancellationToken);
        if (parameter is null)
        {
            parameter = new SystemParameter { Key = ManagedSetParameter, ValueType = "String", Group = "TestData",
                Description = "Identificador del set de datos de prueba administrado.", IsEditable = false };
            _db.SystemParameters.Add(parameter);
        }
        parameter.Value = identifier;
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static string ReadOperationIdentifier(ExecutionQueueItem operation)
        => TestDataSetIdentifier.Normalize(JsonSerializer.Deserialize<TestDataQueuePayload>(operation.PayloadJson, JsonOptions)?.SetIdentifier);

    private static DemoDataStatusDto WithDefinition(DemoDataStatusDto status, TestDataSetDefinition definition)
        => status with { SetIdentifier = definition.Identifier, SetName = definition.Name,
            HasManagedRecords = status.HasManagedRecords || status.IsLoaded };
}
