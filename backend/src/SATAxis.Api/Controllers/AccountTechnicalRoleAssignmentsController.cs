using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/accounttechnicalroleassignments")]
[ResourcePermission(TechnicalRolePermissions.Read)]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(PersonPermissions.Read)]
public sealed class AccountTechnicalRoleAssignmentsController : DynamicReadOnlyPublicDtoController<AccountTechnicalRoleAssignment, AccountTechnicalRoleAssignmentResponse, AccountTechnicalRoleAssignmentDynamicQueryDto>
{
    private readonly IAccessCatalogPublicBoundaryService _boundary;

    public AccountTechnicalRoleAssignmentsController(
        ICrudService<AccountTechnicalRoleAssignment> crud,
        IDynamicEntityQueryService<AccountTechnicalRoleAssignment> dynamicQueries,
        IAccessCatalogPublicBoundaryService boundary
    ) : base(crud, dynamicQueries)
    {
        _boundary = boundary;
    }

    protected override Task<AccountTechnicalRoleAssignmentResponse> ToResponseAsync(
        AccountTechnicalRoleAssignment entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<AccountTechnicalRoleAssignmentResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccountTechnicalRoleAssignment> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }
}
