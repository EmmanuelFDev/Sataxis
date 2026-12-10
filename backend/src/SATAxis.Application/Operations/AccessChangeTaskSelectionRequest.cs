using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessChangeTaskSelectionRequest(
    IReadOnlyList<Guid>? Ids,
    string? OperationReason = null
);
