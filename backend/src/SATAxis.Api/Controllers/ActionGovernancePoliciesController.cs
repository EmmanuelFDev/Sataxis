using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/actiongovernancepolicies")]
[ResourcePermission(ActionGovernancePolicyPermissions.Read)]
public sealed class ActionGovernancePoliciesController
    : DynamicEntityQueryController<ActionGovernancePolicy, ActionGovernancePolicyDynamicQueryDto>
{
    public ActionGovernancePoliciesController(
        ICrudService<ActionGovernancePolicy> crud,
        IDynamicEntityQueryService<ActionGovernancePolicy> dynamicQueries
    )
        : base(crud, dynamicQueries)
    {
    }
}
