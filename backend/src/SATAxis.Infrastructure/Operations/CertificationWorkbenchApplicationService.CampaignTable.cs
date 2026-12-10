using SATAxis.Application.Auth;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService
{
    public async Task<UseCaseResponse> GetCampaignTableAsync(CertificationCampaignTableQuery query,CancellationToken cancellationToken)
    {
        if(query.ContextIds?.Length>100||query.LaunchingIds?.Length>100)
            return UseCaseResponse.BadRequest("La consulta admite hasta cien Campañas de contexto o en espera de ejecución.");
        if(query.Search?.Length>512) return UseCaseResponse.BadRequest("La búsqueda admite hasta 512 caracteres.");
        if(query.SortBy is not(null or "" or "name" or "code" or "status" or "endDate" or "nextExecutionAt")
            ||query.SortDir is not(null or "" or "asc" or "desc")) return UseCaseResponse.BadRequest("El orden de Campañas no es válido.");
        if(query.Status is not(null or "" or "all" or "Draft" or "Scheduled" or "PendingExecution" or "Running" or "Paused"
            or "PendingVerification" or "Completed" or "Cancelled" or "Failed")) return UseCaseResponse.BadRequest("El estado de Campaña no es válido.");
        var roots = _db.Query<CertificationCampaign>();
        var actor = await _currentActorResolver.ResolveAsync(cancellationToken);
        var manageWithinCompany = await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.ManageWithinCompany, cancellationToken);
        var manageAcrossCompanies = await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.ManageAcrossCompanies, cancellationToken);
        if (!await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.ReadAcrossCompanies, cancellationToken))
        {
            if (actor is null || !actor.CompanyId.HasValue)
                return UseCaseResponse.Forbidden("Tu Usuario del Sistema debe estar asociado a una Identidad activa con Empresa para consultar campañas.");
            roots = roots.Where(item => item.CompanyId == actor.CompanyId);
            if (!manageWithinCompany && !manageAcrossCompanies) roots = roots.Where(item => item.OwnerPersonId == actor.PersonId);
        }
        var canDelete = await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.Delete, cancellationToken);
        return UseCaseResponse.Ok(await _campaignQueryService.GetCampaignTableAsync(roots, canDelete, query, cancellationToken,
            campaign => CanManageListedCampaign(campaign, actor, manageWithinCompany, manageAcrossCompanies)));
    }

    private static bool CanManageListedCampaign(CertificationCampaign campaign, CertificationWorkbenchCampaignActor? actor,
        bool manageWithinCompany, bool manageAcrossCompanies)
        => manageAcrossCompanies || actor is { CompanyId: not null, PersonId: not null }
            && campaign.CompanyId == actor.CompanyId && (manageWithinCompany || campaign.OwnerPersonId == actor.PersonId);
}
