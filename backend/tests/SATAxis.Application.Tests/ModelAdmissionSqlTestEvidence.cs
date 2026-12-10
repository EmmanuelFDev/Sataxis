using System.Text.Json.Nodes;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

internal static class ModelAdmissionSqlTestEvidence
{
    // Comprueba la lectura del contrato anterior; esta tarea no se ejecuta ni aprueba.
    internal static void RemoveAdmission(ExecutionQueueItem task)
    {
        var payload = JsonNode.Parse(task.PayloadJson)!.AsObject(); payload.Remove("modelAdmission");
        task.PayloadJson = payload.ToJsonString();
    }
}
