using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accesschangeentitysnapshots")]
[ResourcePermission(ChangeTaskPermissions.Read)]
public sealed class AccessChangeEntitySnapshotsController
    : DynamicSearchController<AccessChangeEntitySnapshot, AccessChangeEntitySnapshotDynamicQueryDto>
{
    public AccessChangeEntitySnapshotsController(
        IDynamicEntityQueryService<AccessChangeEntitySnapshot> dynamicQueries)
        : base(dynamicQueries)
    {
    }
}
