using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/sodviolations")]
[ResourcePermission(SoDViolationPermissions.Read)]
public sealed class SoDViolationsController : DynamicPublicDtoCrudController<SoDViolation, SoDViolationResponse, SaveSoDViolationRequest, SoDViolationDynamicQueryDto>
{
    private readonly IAccessCatalogPublicBoundaryService _boundary;

    public SoDViolationsController(
        ICrudService<SoDViolation> crud,
        IAccessCatalogPublicBoundaryService boundary,
        IDynamicEntityQueryService<SoDViolation> dynamicQueries
    ) : base(crud, dynamicQueries)
    {
        _boundary = boundary;
    }

    [NonAction]
    public override Task<ActionResult<SoDViolationResponse>> Create(
        SaveSoDViolationRequest request,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("La evidencia SoD sólo puede generarse mediante su evaluación.");

    protected override Task<OperationResult<SoDViolation>> ResolveAsync(
        SaveSoDViolationRequest request,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<SoDViolationResponse> ToResponseAsync(
        SoDViolation entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<SoDViolationResponse>> ToResponsesAsync(
        IReadOnlyCollection<SoDViolation> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }

    [NonAction]
    public override Task<ActionResult<SoDViolationResponse>> Update(
        Guid id,
        SaveSoDViolationRequest request,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("La evidencia SoD no admite edición administrativa genérica.");

    [NonAction]
    public override Task<ActionResult<SoDViolationResponse>> UpdateViaPost(
        Guid id,
        SaveSoDViolationRequest request,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException("La evidencia SoD no admite edición administrativa genérica.");

    [NonAction]
    public override Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    [NonAction]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }
}
