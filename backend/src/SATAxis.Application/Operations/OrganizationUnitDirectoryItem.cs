using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitDirectoryItem(
    Guid Id,
    string Code,
    string Name,
    Guid OrganizationUnitTypeId,
    string TypeCode,
    string TypeName,
    Guid? ParentOrganizationUnitId,
    Guid? CompanyId,
    Guid? ResponsiblePersonId,
    string Status,
    string Description,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    byte[] RowVersion
);
