using System.Text.Json.Serialization;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApplicationPermissionDraftChange(Guid Key, Guid? Id, string Operation,
    SaveTechnicalPermissionModelRequest? Definition, string? RowVersion);
