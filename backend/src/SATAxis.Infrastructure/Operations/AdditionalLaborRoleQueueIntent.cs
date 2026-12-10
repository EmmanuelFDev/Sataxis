using System.Text.Json.Serialization;

namespace SATAxis.Infrastructure.Operations;

internal sealed record AdditionalLaborRoleQueueIntent(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long PersonId,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long LaborRoleId);
