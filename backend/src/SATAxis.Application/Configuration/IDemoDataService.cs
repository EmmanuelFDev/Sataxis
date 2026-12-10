using SATAxis.Application.TestData;

namespace SATAxis.Application.Configuration;

public interface IDemoDataService
{
    IReadOnlyList<TestDataSetDefinition> GetSets();
    TestDataSetDefinition GetSetDefinition(string? setIdentifier = null);

    Task<DemoDataStatusDto> GetStatusAsync(
        CancellationToken cancellationToken = default
    );

    // Solicitudes no bloqueantes expuestas por la API. El trabajo pesado se
    // ejecuta exclusivamente en el servicio Windows SATAxisWorker.
    Task<DemoDataStatusDto> RequestLoadAsync(
        string? comment,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> RequestActivateAsync(
        string? comment,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> RequestDeactivateAsync(
        string? comment,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> RequestRemoveAsync(
        string? comment,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    // Sobrecargas simples utilizadas por pruebas y procesos internos sin UI.
    Task<DemoDataStatusDto> LoadAsync(
        string? comment,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> ActivateAsync(
        string? comment,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> DeactivateAsync(
        string? comment,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> RemoveAsync(
        string? comment,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    // Operaciones internas con progreso persistente. Se usan desde SATAxisWorker.
    Task<DemoDataStatusDto> LoadAsync(
        string? comment,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> ActivateAsync(
        string? comment,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> DeactivateAsync(
        string? comment,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

    Task<DemoDataStatusDto> RemoveAsync(
        string? comment,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken = default,
        string? setIdentifier = null
    );

}
