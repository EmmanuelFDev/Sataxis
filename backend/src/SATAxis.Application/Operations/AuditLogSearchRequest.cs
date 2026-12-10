using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AuditLogSearchRequest(
    int Page,
    int PageSize,
    string? Search,
    string? Category,
    string? Result,
    string? Module,
    string? Severity,
    string? CorrelationId,
    DateTimeOffset? From,
    DateTimeOffset? To,
    bool IncludeTechnical,
    string? SortBy = null,
    string? SortDir = null
);
