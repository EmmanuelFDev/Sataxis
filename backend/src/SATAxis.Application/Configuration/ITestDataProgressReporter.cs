namespace SATAxis.Application.Configuration;

/// <summary>
/// Puerto de progreso para operaciones largas de datos de prueba. La capa de
/// infraestructura informa fases de negocio sin depender del Worker ni de la API.
/// El host batch decide cómo persistir el progreso y cómo comprobar cancelaciones.
/// </summary>
public interface ITestDataProgressReporter
{
    Task ReportAsync(
        TestDataProgressUpdate update,
        CancellationToken cancellationToken = default
    );

    Task CheckpointAsync(
        CancellationToken cancellationToken = default
    );
}
