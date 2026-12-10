using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public sealed class ReportDefinitionExecutionBlockedException(
    string code,
    string message,
    Guid? deletionTaskId = null) : InvalidOperationException(message)
{
    public string Code { get; } = code;
    public Guid? DeletionTaskId { get; } = deletionTaskId;
}
