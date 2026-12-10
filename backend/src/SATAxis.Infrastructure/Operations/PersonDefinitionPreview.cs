using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class PersonDefinitionPreview
{
    // Mismo contrato que la definición integral de Aplicación: validadores reales,
    // sin efectos externos ni cambios confirmados durante la evaluación.
    internal static async Task<T> RunAsync<T>(SataxisDbContext db, long personId, Func<Task<T>> validate, CancellationToken ct)
    {
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("La evaluación del guardado completo requiere una transacción relacional.");
        const string savepoint = "ValidatePersonDefinition";
        await transaction.CreateSavepointAsync(savepoint, ct);
        try
        {
            using var definition = new PersonDefinitionExecution(db, personId, applying: false);
            return await validate();
        }
        finally
        {
            await transaction.RollbackToSavepointAsync(savepoint, CancellationToken.None);
            db.ChangeTracker.Clear();
            await transaction.ReleaseSavepointAsync(savepoint, ct);
        }
    }
}
