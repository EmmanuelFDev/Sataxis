using System.Text.Json.Serialization;

namespace SATAxis.Infrastructure.Operations;

internal sealed record AdditionalLaborRoleRemovalQueueIntent(
    [property: JsonPropertyName("personId"), JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long PersonId,
    [property: JsonPropertyName("assignmentId"), JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long AssignmentId);
