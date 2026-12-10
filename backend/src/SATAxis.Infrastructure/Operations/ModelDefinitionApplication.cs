using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Evidencia de una definición después de comprobar el dueño y el circuito de gobierno.</summary>
internal sealed record ModelDefinitionApplication(long EntityId, string OperationType, string Version,
    string BeforeJson, string AfterJson, OperationReasonContinuation OperationReason, long? JobId, ModelChangeRequest? Request)
{
    internal static ModelDefinitionApplication FromJob(ExecutionQueueItem job, AccessChangeEntitySnapshot snapshot,
        GovernedCommandApplicationCheckpoint checkpoint) =>
        new(job.EntityId!.Value, job.OperationType, checkpoint.CapturedVersion, snapshot.BeforeJson, snapshot.AfterJson,
            checkpoint.OperationReason, job.Id, null);

    internal static ModelDefinitionApplication FromRequest(ModelChangeRequest request)
    {
        using var checkpoint = JsonDocument.Parse(request.Snapshot.ApplicationCheckpointJson
            ?? throw new InvalidOperationException("La solicitud no conserva su versión de aplicación."));
        var version = checkpoint.RootElement.GetProperty("rowVersion").GetString()
            ?? throw new InvalidOperationException("Falta la versión de la definición.");
        var reason = OperationReasonContinuation.FromPayload(request.PayloadJson, request.PublicId)
            ?? throw new InvalidOperationException("La solicitud no conserva la procedencia del Motivo.");
        return new(request.EntityId, request.OperationType, version, request.Snapshot.BeforeJson,
            request.Snapshot.AfterJson, reason, null, request);
    }

    internal void RequireVersion(byte[] current) => UpdateVersion.RequireMatch(Version, current);

    internal void RequireBaseVersion(string? version)
    {
        if (version != Version)
            throw new InvalidOperationException("La versión base no coincide con la evidencia de registro del comando.");
    }

    internal void RequireOperations(JsonElement payload, IReadOnlyList<string> operations)
        => ModelChangeOperations.RequireCoverage(payload, operations, OperationType);
}
