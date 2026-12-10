using Microsoft.Data.SqlClient;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>
/// Ejecuta un cambio ya autorizado por su llamador. No decide gobierno ni acceso esperado.
/// Serializa escritores SATAxis; acepta la ventana de concurrencia con administradores externos.
/// </summary>
public sealed class SapRoleWriteService(SataxisDbContext db, SapRoleClient client)
{
    public async Task<SapRoleWriteResult> ExecuteOptimisticAsync(IReadOnlyDictionary<string, string> configuration,
        SapRoleChangeRequest request, CancellationToken cancellationToken = default,
        Func<CancellationToken, Task>? beforeMutation = null,
        Func<SapRoleChangePlan, CancellationToken, Task>? validatePlan = null)
    {
        SapRoleChangePlanner.Validate(request);
        if (!SapRoleChangePrecondition.IsValidScope(request.AccountSourceScope))
            throw new ArgumentException("La escritura requiere el ámbito canónico del origen de la Cuenta.");
        var values = new Dictionary<string, string>(configuration, StringComparer.OrdinalIgnoreCase);
        var mutationPossible = false;
        SapRoleChangePlan? plan = null;
        SapBridgeResponse? write = null;
        try
        {
            var settings = SapRoleClient.CreateSettings(values);
            settings.Password = "";
            await using var gate = await SapRoleWriteLock.TryAcquireAsync(db, settings.Client, request.AccountName, cancellationToken);
            if (gate is null) return new("Conflict", "AccountBusy", "Otra operación de SATAxis está modificando los roles de esta Cuenta SAP.");
            plan = await client.PrepareRoleChangeAsync(values, request, cancellationToken);
            if (!plan.Success)
                return new(plan.ErrorCode is "ConcurrentRoleChange" or "AccountSourceChanged" or "AccountNameChanged" ? "Conflict" : "Rejected", plan.ErrorCode, plan.Message)
                { TechnicalErrorType = plan.TechnicalErrorType, Returns = plan.Returns };
            if (!plan.RequiresChange)
                return new("NoChange", "", "La lectura fresca ya contiene el estado solicitado. No se escribió en SAP.")
                { Before = plan.Before, Proposed = plan.After, Observed = plan.Before };
            await gate.EnsureHeldAsync(cancellationToken);
            if (validatePlan is not null) await validatePlan(plan, cancellationToken);
            if (beforeMutation is not null) await beforeMutation(cancellationToken);
            await gate.EnsureHeldAsync(cancellationToken);
            // Conservador ante cualquier falla del transporte a partir del envío. Sin reintentos.
            mutationPossible = true;
            write = await client.ApplyUserRolesAsync(values, plan, cancellationToken);
            mutationPossible = write.MutationPossible;
            if (!write.Success && !mutationPossible)
                return new(write.ErrorCode is "ConcurrentRoleChange" or "ConcurrentCompositionChange" ? "Conflict" : "Rejected", write.ErrorCode, write.Message)
                { Before = plan.Before, Proposed = plan.After, TechnicalErrorType = write.TechnicalErrorType, Returns = write.Returns };
            // Un proceso nuevo obliga a una sesión fresca, fuera del buffer usado por la escritura.
            // Si se cancela después del envío, el resultado sigue siendo incierto.
            var observed = await client.ReadUserRolesAsync(values, request.AccountName, cancellationToken);
            await gate.EnsureHeldAsync(cancellationToken);
            if (!write.Success || !observed.Success || !SapRoleAssignmentValidation.AreEquivalent(plan.After.ToArray(), observed.Roles))
                return new("Uncertain", "OutcomeUncertain", "El resultado SAP no quedó confirmado. Revisar la lectura actual; no reintentar ni restaurar automáticamente.")
                {
                    MutationPossible = mutationPossible, Before = plan.Before, Proposed = plan.After,
                    Observed = observed.Success ? Array.AsReadOnly(observed.Roles) : Array.Empty<SapRoleAssignment>(),
                    TechnicalErrorType = write.TechnicalErrorType.Length != 0 ? write.TechnicalErrorType : observed.TechnicalErrorType,
                    Returns = Array.AsReadOnly(write.Returns.Concat(observed.Returns).ToArray())
                };
            return new("Applied", "", "Se modificaron los roles SAP y una sesión nueva verificó el conjunto completo. La verificación acredita ese instante.")
            {
                MutationPossible = true, Before = plan.Before, Proposed = plan.After,
                Observed = Array.AsReadOnly(observed.Roles), Returns = Array.AsReadOnly(write.Returns.Concat(observed.Returns).ToArray())
            };
        }
        catch (Exception error) when ((error is SqlException or InvalidOperationException or OperationCanceledException)
            && error is not ExecutionQueueLeaseLostException
            && error is not SataxisExecutionException { ErrorCode: "EXECUTION_CONTROL_REQUESTED" })
        {
            if (!mutationPossible && error is OperationCanceledException) throw;
            return new(mutationPossible ? "Uncertain" : "Rejected", mutationPossible ? "OutcomeUncertain"
                    : error is SapRoleWriteBlockedException blocked ? blocked.Code : "WriteCoordinationFailed",
                mutationPossible ? "No se pudo confirmar la operación SAP. Puede haber efectos externos; no reintentar automáticamente."
                    : error is SapRoleWriteBlockedException ? error.Message
                    : "No se pudo coordinar la escritura SAP. No se envió la asignación.")
            {
                MutationPossible = mutationPossible, TechnicalErrorType = error.GetType().FullName ?? "",
                Before = plan?.Before ?? Array.Empty<SapRoleAssignment>(), Proposed = plan?.After ?? Array.Empty<SapRoleAssignment>(),
                Returns = write?.Returns ?? Array.Empty<SapReturnMessage>()
            };
        }
        finally { foreach (var key in values.Keys.ToArray()) values[key] = ""; values.Clear(); }
    }
}
