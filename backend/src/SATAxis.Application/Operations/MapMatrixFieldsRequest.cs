using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record MapMatrixFieldsRequest(
    IReadOnlyDictionary<string, string> Mappings,
    int? FirstRow = null,
    int? LastRow = null,
    string? Sheet = null
);
