using SATAxis.Application.Auth;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchRunVerificationService
{
    private readonly IApplicationDataSession _db;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly CertificationWorkbenchCampaignAccessService _campaignAccessService;

    internal CertificationWorkbenchRunVerificationService(
        IApplicationDataSession db,
        ICurrentSysUserService currentSysUser,
        CertificationWorkbenchCampaignAccessService campaignAccessService
    )
    {
        _db = db;
        _currentSysUser = currentSysUser;
        _campaignAccessService = campaignAccessService;
    }

    internal CertificationWorkbenchRunVerificationRequest ReadRequest(
        JsonElement payload
    )
    {
        var comment = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "comment"
        )?.Trim();
        var expectedRowVersion = CertificationWorkbenchPayloadReader.StringProp(
            payload,
            "rowVersion"
        );
        if (string.IsNullOrWhiteSpace(comment))
        {
            return new CertificationWorkbenchRunVerificationRequest(
                null,
                null,
                UseCaseResponse.BadRequest("Ingresá un comentario para dejar constancia de la verificación de la Ejecución.")
            );
        }
        if (comment.Length > 2000)
        {
            return new CertificationWorkbenchRunVerificationRequest(
                null,
                null,
                UseCaseResponse.BadRequest("El comentario de verificación no puede superar los 2000 caracteres.")
            );
        }
        if (string.IsNullOrWhiteSpace(expectedRowVersion))
        {
            return new CertificationWorkbenchRunVerificationRequest(
                null,
                null,
                UseCaseResponse.BadRequest("Falta la versión de la Ejecución. Actualizá el detalle antes de verificar.")
            );
        }

        return new CertificationWorkbenchRunVerificationRequest(
            comment,
            expectedRowVersion,
            null
        );
    }

    internal async Task<CertificationWorkbenchRunVerificationContext> LoadContextAsync(
        Guid runPublicId,
        CancellationToken cancellationToken
    )
    {
        var run = await _db.Query<CertificationCampaignRun>().FirstOrDefaultAsync(
            x => x.PublicId == runPublicId,
            cancellationToken
        );
        if (run is null)
        {
            return new CertificationWorkbenchRunVerificationContext(
                null,
                null,
                null,
                UseCaseResponse.NotFound()
            );
        }

        var campaign = await _db.QueryAll<CertificationCampaign>().FirstOrDefaultAsync(
            x => x.Id == run.CertificationCampaignId,
            cancellationToken
        );
        if (campaign is null)
        {
            return new CertificationWorkbenchRunVerificationContext(
                null,
                null,
                null,
                UseCaseResponse.NotFound()
            );
        }

        var companyAccessError = await _campaignAccessService.ValidateCompanyAccessAsync(
            campaign,
            cancellationToken
        );
        if (companyAccessError is not null)
        {
            return new CertificationWorkbenchRunVerificationContext(
                null,
                null,
                null,
                companyAccessError
            );
        }

        var actor = await _db.Query<SysUser>()
            .Where(x => x.PublicId == _currentSysUser.SysUserPublicId!.Value
                && x.IsActive)
            .Select(x => new
            {
                x.Id,
                x.PersonId
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (actor is null)
        {
            return new CertificationWorkbenchRunVerificationContext(
                null,
                null,
                null,
                UseCaseResponse.Forbidden("El Usuario del Sistema no existe o no está activo.")
            );
        }
        if (actor.PersonId is long personId)
        {
            var person = await _db.Query<Person>().Where(x => x.Id == personId)
                .Select(x => new { x.EmploymentStatus }).FirstOrDefaultAsync(cancellationToken);
            if (person is null || !PersonEmploymentStatuses.IsActive(person.EmploymentStatus))
                return new(null, null, null, UseCaseResponse.Forbidden("La Identidad verificadora no está activa."));
        }
        if (!await _campaignAccessService.HasPermissionAsync(CertificationCampaignRunPermissions.VerifyOtherVerifiers, cancellationToken)
            && (
                !actor.PersonId.HasValue
                || actor.PersonId != run.OwnerPersonIdSnapshot
            ))
        {
            return new CertificationWorkbenchRunVerificationContext(
                null,
                null,
                null,
                UseCaseResponse.Forbidden("No sos la Identidad verificadora asignada y no tenés permiso para verificar en su lugar.")
            );
        }

        return new CertificationWorkbenchRunVerificationContext(
            run,
            campaign,
            actor.Id,
            null
        );
    }

    internal bool MatchesExpectedRowVersion(
        CertificationCampaignRun run,
        string expectedRowVersion
    )
    {
        return string.Equals(
            expectedRowVersion,
            Convert.ToBase64String(run.RowVersion),
            StringComparison.Ordinal
        );
    }

    internal object Snapshot(
        CertificationCampaignRun run
    )
    {
        return new
        {
            run.Status,
            run.VerifiedBySysUserId,
            run.VerifiedAt,
            run.VerificationComment
        };
    }
}
