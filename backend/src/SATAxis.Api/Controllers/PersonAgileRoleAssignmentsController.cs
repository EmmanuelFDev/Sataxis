using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/personroleassignments")]
[ResourcePermission(PersonPermissions.Read)]
public sealed class PersonAgileRoleAssignmentsController : DynamicEntityQueryController<PersonAgileRoleAssignment, PersonAgileRoleAssignmentDynamicQueryDto>
{
    public PersonAgileRoleAssignmentsController(
        ICrudService<PersonAgileRoleAssignment> crud,
        IDynamicEntityQueryService<PersonAgileRoleAssignment> dynamicQueries
    ) : base(crud, dynamicQueries) { }
}
