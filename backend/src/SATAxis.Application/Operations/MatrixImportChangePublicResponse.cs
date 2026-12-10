using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record MatrixImportChangePublicResponse(
    Guid BatchId,
    Guid SecurityMatrixId,
    Guid? PreviousVersionId,
    Guid NewVersionId,
    string BusinessKey,
    string NewValuesJson,
    DateTimeOffset CreatedAt
);
