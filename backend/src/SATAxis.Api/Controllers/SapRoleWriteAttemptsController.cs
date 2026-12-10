using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/saprolewriteattempts")]
[ResourcePermission(AccessOperationPermissions.ReadEvidence)]
public sealed class SapRoleWriteAttemptsController
    : DynamicEntityQueryController<SapRoleWriteAttempt, SapRoleWriteAttemptDynamicQueryDto>
{
    public SapRoleWriteAttemptsController(
        ICrudService<SapRoleWriteAttempt> crud,
        IDynamicEntityQueryService<SapRoleWriteAttempt> dynamicQueries)
        : base(crud, dynamicQueries)
    {
    }
}
