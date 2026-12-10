using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[Route("api/personorganizationalmovements")]
[ApiController]
[ResourcePermission(PersonPermissions.Read)]
public sealed class PersonOrganizationalMovementsController : DynamicEntityQueryController<PersonOrganizationalMovement, PersonOrganizationalMovementDynamicQueryDto>
{
    public PersonOrganizationalMovementsController(
        ICrudService<PersonOrganizationalMovement> crud,
        IDynamicEntityQueryService<PersonOrganizationalMovement> dynamicQueries
    ) : base(crud, dynamicQueries)
    {
    }
}
