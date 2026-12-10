using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/guilds")]
[ResourcePermission(AgileGuildPermissions.Read)]
public sealed class AgileGuildsController : DynamicEntityQueryController<AgileGuild, AgileGuildDynamicQueryDto>
{
    public AgileGuildsController(
        ICrudService<AgileGuild> crud,
        IDynamicEntityQueryService<AgileGuild> dynamicQueries
    ) : base(crud, dynamicQueries) { }
}
