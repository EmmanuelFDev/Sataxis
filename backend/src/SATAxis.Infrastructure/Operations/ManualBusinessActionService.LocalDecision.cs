using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ManualBusinessActionService
{
    // Las distintas detecciones del mismo caso comparten una sola decisión pendiente.
    internal static IQueryable<ModelChangeRequest> OpenDecisions(SataxisDbContext db, AccessDeviation deviation)
    {
        var ids = db.AccessDeviations.IgnoreQueryFilters().Where(x => !x.IsDeleted && (x.Id == deviation.Id
            || deviation.AccessDeviationCaseId.HasValue && x.AccessDeviationCaseId == deviation.AccessDeviationCaseId))
            .Select(x => x.Id);
        return ModelChangeAdmissionGuard.OpenRequests(db)
            .Where(x => x.EntityType == nameof(AccessDeviation) && ids.Contains(x.EntityId));
    }

    internal static async Task<string> ApplyLocalDecisionAsync(SataxisDbContext db, IAuditWriter audit,
        ModelChangeRequest request, CancellationToken ct)
    {
        var evidence = ModelDefinitionApplication.FromRequest(request);
        using var payload = JsonDocument.Parse(request.PayloadJson);
        evidence.RequireOperations(payload.RootElement, [request.OperationType]);
        var decision = JsonSerializer.Deserialize<DeviationDecisionCommand>(
            payload.RootElement.GetProperty("modelDefinitionJson").GetString()!, Json)
            ?? throw new InvalidOperationException("Falta la resolución del Desvío.");
        var deviation = await db.AccessDeviations.SingleAsync(x => x.Id == request.EntityId && !x.IsDeleted, ct);
        await db.Entry(deviation).ReloadAsync(ct);
        evidence.RequireVersion(deviation.RowVersion);
        if (decision.Id != deviation.PublicId || decision.Request.Comment.Trim() != evidence.OperationReason.Reason)
            throw new InvalidOperationException("La resolución no coincide con el Desvío aprobado.");
        var input = decision.Request with { InternalOperationReasonContext = evidence.OperationReason.Context };
        var service = new AccessReconciliationService(db, audit);
        var saved = request.OperationType switch
        {
            ExecutionOperationTypes.AcceptRisk => await service.AcceptRiskAsync(decision.Id, input, ct),
            ExecutionOperationTypes.MarkFalsePositive => await service.MarkFalsePositiveAsync(decision.Id, input, ct),
            _ => throw new InvalidOperationException("La operación no es una resolución de Desvío.")
        };
        if (saved is null) throw new InvalidOperationException("No se encontró el Desvío.");
        var review = JsonSerializer.Deserialize<DeviationReview>(evidence.AfterJson, Json)!;
        var effective = JsonSerializer.Serialize(review with { Status = saved.Status, Justification = saved.ResolutionNotes }, Json);
        GovernedModelUpdateIntent.RequireSameJson(effective, evidence.AfterJson);
        var result = new ManualBusinessActionExecutionResult(request.OperationType == ExecutionOperationTypes.AcceptRisk
            ? "Se aceptó el riesgo del Desvío." : "Se marcó el Desvío como falso positivo.");
        await audit.WriteOperationReasonAsync("ApplyManualBusinessAction", nameof(AccessDeviation), saved.PublicId,
            null, result, evidence.OperationReason.Reason, evidence.OperationReason.Context, ct, message: result.Message);
        await DeviationDecisionNotice.CaptureAsync(db, saved, request.OperationType, ct, request: request);
        return effective;
    }
}
