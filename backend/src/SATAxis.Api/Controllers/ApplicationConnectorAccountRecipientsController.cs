using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/applicationconnectoraccountrecipients")]
[ResourcePermission(AccountPermissions.ReadRecipients)]
public sealed class ApplicationConnectorAccountRecipientsController : DynamicSearchController<ApplicationConnectorAccountRecipient, ApplicationConnectorAccountRecipientDynamicQueryDto>
{
    public ApplicationConnectorAccountRecipientsController(
        IDynamicEntityQueryService<ApplicationConnectorAccountRecipient> dynamicQueries
    ) : base(dynamicQueries) { }
}
