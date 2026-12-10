using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SecurityCatalogSearchRequest(
    int Page,
    int PageSize,
    string? Search,
    string? SortBy,
    string? SortDir,
    bool? IsActive,
    IReadOnlyCollection<Guid>? SysRoleIds = null,
    string? GroupSource = null
);
