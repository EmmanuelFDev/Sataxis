using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/squads")]
[ResourcePermission(AgileSquadPermissions.Read)]
public sealed class AgileSquadsController : DynamicEntityQueryController<AgileSquad, AgileSquadDynamicQueryDto>
{
    public AgileSquadsController(
        ICrudService<AgileSquad> crud,
        IDynamicEntityQueryService<AgileSquad> dynamicQueries
    ) : base(crud, dynamicQueries) { }
}
