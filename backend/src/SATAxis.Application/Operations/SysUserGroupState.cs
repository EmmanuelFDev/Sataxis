using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SysUserGroupState(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string GroupSource,
    string ExternalAccountName,
    bool GroupIsActive,
    bool Assigned,
    string Source,
    bool CanManage
);
