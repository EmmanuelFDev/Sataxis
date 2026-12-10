using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record UploadMatrixImportRequest(
    Guid MatrixId,
    Guid? TemplateId,
    string FileName,
    string Base64Content,
    string? Delimiter = null,
    string? OperationReason = null
);
