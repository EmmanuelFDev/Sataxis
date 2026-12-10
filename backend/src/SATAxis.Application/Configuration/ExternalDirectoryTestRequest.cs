using SATAxis.Application.Abstractions;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Configuration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ExternalDirectoryTestRequest(
    Guid? TechnicalConnectionId = null,
    string? SearchBaseDn = null
);
