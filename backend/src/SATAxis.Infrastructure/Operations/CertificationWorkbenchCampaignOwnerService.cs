using SATAxis.Application.Auth;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCampaignOwnerService
{
    private readonly IApplicationDataSession _db;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly CertificationWorkbenchCurrentActorResolver _currentActorResolver;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly bool _approvedAcrossCompanies;

    internal CertificationWorkbenchCampaignOwnerService(
        IApplicationDataSession db,
        ICurrentSysUserService currentSysUser,
        CertificationWorkbenchCurrentActorResolver currentActorResolver,
        IResourcePermissionEvaluator? permissions = null,
        bool approvedAcrossCompanies = false
    )
    {
        _db = db;
        _currentSysUser = currentSysUser;
        _currentActorResolver = currentActorResolver;
        _permissions = permissions;
        _approvedAcrossCompanies = approvedAcrossCompanies;
    }

    internal async Task<IQueryable<Person>> FilterSelectableOwnersAsync(
        IQueryable<Person> candidates, CancellationToken cancellationToken)
    {
        candidates = candidates.Where(person => person.CompanyId.HasValue);
        if (await CanManageAcrossCompaniesAsync(cancellationToken)) return candidates;

        var actor = await _currentActorResolver.ResolveAsync(cancellationToken);
        if (actor is null || !actor.PersonId.HasValue || !actor.CompanyId.HasValue)
            return candidates.Where(_ => false);

        return candidates.Where(person => person.CompanyId == actor.CompanyId);
    }

    internal async Task<string?> ValidateOwnerPersonAsync(
        JsonElement payload,
        bool requireActiveSysUser,
        CancellationToken cancellationToken
    )
    {
        var ownerPublicId = CertificationWorkbenchPayloadReader.GuidProp(
            payload,
            "ownerPersonId"
        );
        if (!ownerPublicId.HasValue)
        {
            return requireActiveSysUser
                ? "Seleccioná una Identidad responsable antes de ejecutar o programar la campaña."
                : null;
        }

        var ownerPersonId = await _db.Query<Person>()
            .Where(x => x.PublicId == ownerPublicId.Value)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return await ValidateOwnerPersonAsync(
            ownerPersonId,
            requireActiveSysUser,
            cancellationToken
        );
    }

    internal async Task<string?> ValidateOwnerPersonAsync(
        long? ownerPersonId,
        bool requireActiveSysUser,
        CancellationToken cancellationToken
    )
    {
        if (!ownerPersonId.HasValue)
        {
            return requireActiveSysUser
                ? "Seleccioná una Identidad responsable antes de ejecutar o programar la campaña."
                : null;
        }

        var ownerExists = await _db.Query<Person>()
            .AnyAsync(
                x => x.Id == ownerPersonId.Value,
                cancellationToken
            );
        if (!ownerExists)
        {
            return "La Identidad responsable seleccionada no existe o ya no está activa.";
        }

        if (!requireActiveSysUser)
        {
            return null;
        }

        var hasActiveSysUser = await _db.Query<SysUser>()
            .AnyAsync(
                x => x.PersonId == ownerPersonId.Value && x.IsActive,
                cancellationToken
            );
        return hasActiveSysUser
            ? null
            : "La Identidad responsable debe estar vinculada a un Usuario del Sistema activo antes de ejecutar o programar la campaña.";
    }

    internal async Task<CertificationWorkbenchCampaignOwnership> ResolveCampaignOwnershipAsync(
        JsonElement payload,
        ScopeResult scope,
        CancellationToken cancellationToken
    )
    {
        var ownerPublicId = CertificationWorkbenchPayloadReader.GuidProp(
            payload,
            "ownerPersonId"
        );
        if (!ownerPublicId.HasValue)
        {
            return new CertificationWorkbenchCampaignOwnership(
                null,
                null,
                UseCaseResponse.BadRequest(
                    "Seleccioná una Identidad responsable antes de guardar, ejecutar o programar la campaña."
                )
            );
        }

        var owner = await _db.Query<Person>()
            .Where(x => x.PublicId == ownerPublicId.Value)
            .Select(x => new
            {
                x.Id,
                x.CompanyId
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is null)
        {
            return new CertificationWorkbenchCampaignOwnership(
                null,
                null,
                UseCaseResponse.BadRequest(
                    "La Identidad responsable seleccionada no existe o ya no está activa."
                )
            );
        }

        if (!owner.CompanyId.HasValue)
        {
            return new CertificationWorkbenchCampaignOwnership(
                null,
                null,
                UseCaseResponse.BadRequest(
                    "La Identidad responsable debe pertenecer a una Empresa antes de administrar una campaña."
                )
            );
        }

        var scopePersonIds = scope.PersonIds
            .Distinct()
            .ToArray();
        if (scopePersonIds.Length > 0)
        {
            var personsOutsideCompany = await _db.Query<Person>()
                .CountAsync(
                    x => scopePersonIds.Contains(x.Id)
                        && (
                            !x.CompanyId.HasValue
                            || x.CompanyId.Value != owner.CompanyId.Value
                        ),
                    cancellationToken
                );
            if (personsOutsideCompany > 0)
            {
                return new CertificationWorkbenchCampaignOwnership(
                    null,
                    null,
                    UseCaseResponse.BadRequest(
                        "El alcance contiene Identidades que no pertenecen a la Empresa de la Identidad responsable. Dividí la certificación por Empresa."
                    )
                );
            }
        }

        if (await CanManageAcrossCompaniesAsync(cancellationToken))
        {
            return new CertificationWorkbenchCampaignOwnership(
                owner.Id,
                owner.CompanyId,
                null
            );
        }

        var actor = await _currentActorResolver.ResolveAsync(cancellationToken);
        if (actor is null
            || !actor.PersonId.HasValue
            || !actor.CompanyId.HasValue)
        {
            return new CertificationWorkbenchCampaignOwnership(
                null,
                null,
                UseCaseResponse.Forbidden(
                    "Tu Usuario del Sistema debe estar asociado a una Identidad activa con Empresa para administrar campañas."
                )
            );
        }

        if (actor.CompanyId != owner.CompanyId)
        {
            return new CertificationWorkbenchCampaignOwnership(
                null,
                null,
                UseCaseResponse.Forbidden(
                    "No podés administrar campañas de otra Empresa."
                )
            );
        }

        return new CertificationWorkbenchCampaignOwnership(
            owner.Id,
            owner.CompanyId,
            null
        );
    }

    private async Task<bool> CanManageAcrossCompaniesAsync(CancellationToken ct) =>
        _approvedAcrossCompanies || _permissions is not null && (await _permissions.ReadCurrentAsync(ct))
            .Contains(CertificationCampaignPermissions.ManageAcrossCompanies, StringComparer.Ordinal);
}
