using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/tribes")]
[ResourcePermission(AgileTribePermissions.Read)]
public sealed class AgileTribesController : DynamicEntityQueryController<AgileTribe, AgileTribeDynamicQueryDto>
{
    public AgileTribesController(
        ICrudService<AgileTribe> crud,
        IDynamicEntityQueryService<AgileTribe> dynamicQueries
    ) : base(crud, dynamicQueries) { }
}
