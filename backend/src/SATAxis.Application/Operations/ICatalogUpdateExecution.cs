namespace SATAxis.Application.Operations;

/// <summary>Ejecuta una edición de catálogo conservando sus validaciones hasta confirmar el guardado.</summary>
public interface ICatalogUpdateExecution
{
    Task<TResult> ExecuteAsync<TResult>(Func<CancellationToken, Task<TResult>> update, CancellationToken cancellationToken = default);
}
