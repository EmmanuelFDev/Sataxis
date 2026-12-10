using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/agile/structureroleconfigurations")]
[ResourcePermission(AgileRolePermissions.Read)]
public sealed class AgileStructureRoleConfigurationsController : DynamicEntityQueryController<AgileStructureRoleConfiguration, AgileStructureRoleConfigurationDynamicQueryDto>
{
    public AgileStructureRoleConfigurationsController(
        ICrudService<AgileStructureRoleConfiguration> crud,
        IDynamicEntityQueryService<AgileStructureRoleConfiguration> dynamicQueries
    ) : base(crud, dynamicQueries) { }
}
