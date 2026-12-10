using System.Text.Json.Serialization;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApplicationRoleDraftChange(Guid Key, Guid? Id, string Operation,
    SaveTechnicalRoleModelRequest? Definition, string? RowVersion);
