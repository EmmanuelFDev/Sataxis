using SATAxis.Application.TestData.Sets.Default;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.TestData;

namespace SATAxis.Worker.QueueProcessing;

/// <summary>
/// Ejecuta las operaciones extensas del conjunto de datos de prueba fuera del
/// request HTTP. Este handler corre exclusivamente dentro del servicio Windows
/// SATAxisWorker y reporta progreso persistente en la cola imports.
/// </summary>
public sealed class TestDataQueueJobHandler : IExecutionQueueJobHandler
{
    private readonly IDemoDataService _testData;
    private readonly IRuntimeDatabaseReadinessService _runtimeReadiness;

    public TestDataQueueJobHandler(
        IDemoDataService testData,
        IRuntimeDatabaseReadinessService runtimeReadiness
    )
    {
        _testData = testData;
        _runtimeReadiness = runtimeReadiness;
    }

    public bool IsFallback => false;

    public bool CanHandle(
        string jobType
    )
    {
        return TestDataQueueJobTypes.All.Contains(jobType);
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        var comment = context.Payload.GetString(
            "comment",
            "Operación ejecutada por SATAxisWorker desde Configuración.");
        var setIdentifier = context.Payload.GetString("setIdentifier", string.Empty);
        var definition = _testData.GetSetDefinition(setIdentifier);

        await context.UpdateProgressAsync(5, 0, 100, "Validando esquema y permisos runtime", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        await _runtimeReadiness.ValidateTestDataAsync(cancellationToken);
        await context.UpdateProgressAsync(7, 0, 100, "Contrato runtime aprobado; preparando datos de prueba", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);

        var reporter = new WorkerTestDataProgressReporter(context);
        DemoDataStatusDto result;
        switch (context.Item.JobType)
        {
            case TestDataQueueJobTypes.Load:
                await context.UpdateProgressAsync(10, 10, 100, "Generando organización, identidades y posiciones", cancellationToken);
                result = await _testData.LoadAsync(comment, reporter, cancellationToken, definition.Identifier);
                break;
            case TestDataQueueJobTypes.Activate:
                await context.UpdateProgressAsync(20, 20, 100, "Activando el conjunto de datos de prueba", cancellationToken);
                result = await _testData.ActivateAsync(comment, reporter, cancellationToken, definition.Identifier);
                break;
            case TestDataQueueJobTypes.Deactivate:
                await context.UpdateProgressAsync(20, 20, 100, "Desactivando el conjunto de datos de prueba", cancellationToken);
                result = await _testData.DeactivateAsync(comment, reporter, cancellationToken, definition.Identifier);
                break;
            case TestDataQueueJobTypes.Remove:
                await context.UpdateProgressAsync(10, 10, 100, "Retirando únicamente los registros administrados por el manifiesto", cancellationToken);
                result = await _testData.RemoveAsync(comment, reporter, cancellationToken, definition.Identifier);
                break;
            default:
                throw new InvalidOperationException($"Operación de datos de prueba no soportada: {context.Item.JobType}");
        }

        if (context.Item.JobType == TestDataQueueJobTypes.Load)
        {
            if (!definition.ExpectedCounts.IsComplete(result))
            {
                throw new InvalidOperationException(
                    $"La carga no alcanzó el contrato esperado: " +
                    $"Set: {definition.Name}. Esperados: Personas={definition.ExpectedCounts.People}, Plataformas={definition.ExpectedCounts.TechnicalPlatforms}, " +
                    $"Aplicaciones={definition.ExpectedCounts.BusinessApplications}, Campañas={definition.ExpectedCounts.Campaigns}; " +
                    $"obtenidos: cargado={result.IsLoaded}, Personas={result.People}, Plataformas={result.TechnicalPlatforms}, " +
                    $"Aplicaciones={result.BusinessApplications}, Campañas={result.Campaigns}.");
            }
        }

        return result;
    }

    private sealed class WorkerTestDataProgressReporter : ITestDataProgressReporter
    {
        private readonly ExecutionQueueJobContext _context;

        public WorkerTestDataProgressReporter(
            ExecutionQueueJobContext context
        )
        {
            _context = context;
        }

        public async Task ReportAsync(
            TestDataProgressUpdate update,
            CancellationToken cancellationToken = default
        )
        {
            await _context.UpdateProgressAsync(
                update.Percent,
                update.Current,
                update.Total,
                update.Message,
                cancellationToken);
            await _context.EnsureCanContinueAsync(cancellationToken);
        }

        public Task CheckpointAsync(
            CancellationToken cancellationToken = default
        )
        {
            return _context.EnsureCanContinueAsync(cancellationToken);
        }
    }

}
