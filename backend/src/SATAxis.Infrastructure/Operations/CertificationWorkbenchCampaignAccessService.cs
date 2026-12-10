using SATAxis.Application.Auth;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCampaignAccessService
{
    private readonly IApplicationDataSession _db;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly CertificationWorkbenchCurrentActorResolver _currentActorResolver;
    private readonly long? _approvedCampaignId;

    internal CertificationWorkbenchCampaignAccessService(
        IApplicationDataSession db,
        ICurrentSysUserService currentSysUser,
        CertificationWorkbenchCurrentActorResolver currentActorResolver,
        long? approvedCampaignId = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _permissions = permissions;
        _currentActorResolver = currentActorResolver;
        _approvedCampaignId = approvedCampaignId;
    }

    internal async Task<CertificationWorkbenchManagedCampaign> LoadManagedCampaignAsync(
        Guid publicId,
        CancellationToken cancellationToken
    )
    {
        var campaign = await _db.Query<CertificationCampaign>().FirstOrDefaultAsync(
            x => x.PublicId == publicId,
            cancellationToken
        );
        if (campaign is null)
        {
            return new CertificationWorkbenchManagedCampaign(
                null,
                UseCaseResponse.NotFound()
            );
        }

        var authorizationError = await ValidateManageAccessAsync(
            campaign,
            cancellationToken
        );
        if (authorizationError is not null)
        {
            return new CertificationWorkbenchManagedCampaign(
                null,
                authorizationError
            );
        }

        return new CertificationWorkbenchManagedCampaign(
            campaign,
            null
        );
    }

    internal async Task<UseCaseResponse?> ValidateManageAccessAsync(
        CertificationCampaign campaign,
        CancellationToken cancellationToken
    )
    {
        // Sólo el aplicador interno, después de validar el checkpoint completo, aporta esta autoridad.
        if (_approvedCampaignId == campaign.Id) return null;
        if (await HasPermissionAsync(CertificationCampaignPermissions.ManageAcrossCompanies, cancellationToken))
        {
            return null;
        }

        var actor = await _currentActorResolver.ResolveAsync(cancellationToken);
        if (actor is null
            || !actor.PersonId.HasValue
            || !actor.CompanyId.HasValue)
        {
            return UseCaseResponse.Forbidden("Tu Usuario del Sistema debe estar asociado a una Identidad activa con Empresa para administrar campañas.");
        }
        if (!campaign.CompanyId.HasValue
            || campaign.CompanyId != actor.CompanyId)
        {
            return UseCaseResponse.NotFound();
        }
        if (!await HasPermissionAsync(CertificationCampaignPermissions.ManageWithinCompany, cancellationToken)
            && campaign.OwnerPersonId != actor.PersonId)
        {
            return UseCaseResponse.Forbidden("La campaña tiene otra Identidad responsable y no tenés permiso para gestionar campañas de otros responsables.");
        }

        return null;
    }

    internal async Task<UseCaseResponse?> ValidateCompanyAccessAsync(
        CertificationCampaign campaign,
        CancellationToken cancellationToken
    )
    {
        if (await HasPermissionAsync(CertificationCampaignPermissions.ReadAcrossCompanies, cancellationToken))
        {
            return null;
        }

        var actor = await _currentActorResolver.ResolveAsync(cancellationToken);
        if (actor is null
            || !actor.CompanyId.HasValue)
        {
            return UseCaseResponse.Forbidden("Tu Usuario del Sistema debe estar asociado a una Identidad activa con Empresa para consultar campañas.");
        }

        return campaign.CompanyId.HasValue
            && campaign.CompanyId == actor.CompanyId
                ? null
                : UseCaseResponse.NotFound();
    }

    internal async Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken)
        => _permissions is not null
            && (await _permissions.ReadCurrentAsync(cancellationToken)).Contains(permission, StringComparer.Ordinal);
}
