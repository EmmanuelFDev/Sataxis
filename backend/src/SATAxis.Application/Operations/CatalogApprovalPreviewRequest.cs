using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CatalogApprovalPreviewRequest(string EntityType, string Operation, Guid EntityId, string? RowVersion = null);
