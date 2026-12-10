using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record MatrixImportWarningPublicResponse(
    Guid BatchId,
    string Code,
    string Message
);
