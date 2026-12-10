using SATAxis.Application.Auth;

using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed class CertificationService : ICertificationService
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly IAccessRemediationTaskService? _remediation;

    public CertificationService(
        SataxisDbContext db,
        IAuditWriter audit,
        ICurrentSysUserService currentSysUser,
        IAccessRemediationTaskService? remediation = null
    )
    {
        _db = db;
        _audit = audit;
        _currentSysUser = currentSysUser;
        _remediation = remediation;
    }

    public async Task<IReadOnlyList<CertificationItem>> GetItemsAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        var campaign = await ResolveCampaignAsync(campaignId, cancellationToken, includeDeleted: true);
        return campaign is null ? Array.Empty<CertificationItem>() : await _db.CertificationItems.AsNoTracking().Where(x => x.CertificationCampaignId == campaign.Id).OrderBy(x => x.SequenceNumber).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CertificationCampaignEvent>> GetCampaignEventsAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        var campaign = await ResolveCampaignAsync(campaignId, cancellationToken, includeDeleted: true);
        return campaign is null ? Array.Empty<CertificationCampaignEvent>() : await _db.CertificationCampaignEvents.AsNoTracking().Where(x => x.CertificationCampaignId == campaign.Id).OrderBy(x => x.OccurredAt).ToListAsync(cancellationToken);
    }

    public Task<CertificationItem?> GetItemAsync(
        Guid itemId,
        CancellationToken cancellationToken = default
    )
    {
        return ResolveItemAsync(itemId, useTracking: false, cancellationToken);
    }

    public async Task<IReadOnlyList<CertificationItemPublicResponse>> GetPublicItemsAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        var campaign = await ResolveCampaignAsync(campaignId, cancellationToken, includeDeleted: true);
        if (campaign is null)
        {
            return Array.Empty<CertificationItemPublicResponse>();
        }
        return await ProjectPublicItems(_db.CertificationItems.AsNoTracking()
                .Where(item => item.CertificationCampaignId == campaign.Id)
                .OrderBy(item => item.SequenceNumber))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CertificationCampaignEventPublicResponse>> GetPublicCampaignEventsAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        var campaign = await ResolveCampaignAsync(campaignId, cancellationToken, includeDeleted: true);
        if (campaign is null)
        {
            return Array.Empty<CertificationCampaignEventPublicResponse>();
        }
        return await _db.CertificationCampaignEvents.AsNoTracking()
            .Where(@event => @event.CertificationCampaignId == campaign.Id)
            .OrderBy(@event => @event.OccurredAt)
            .Select(@event => new CertificationCampaignEventPublicResponse(
                campaign.PublicId,
                @event.CertificationCampaignRunId.HasValue
                    ? _db.CertificationCampaignRuns.Where(run => run.Id == @event.CertificationCampaignRunId.Value).Select(run => (Guid?)run.PublicId).FirstOrDefault()
                    : null,
                @event.OccurredAt,
                @event.Stage,
                @event.Level,
                @event.Message,
                @event.DetailsJson))
            .ToListAsync(cancellationToken);
    }

    public async Task<CertificationItemPublicResponse?> GetPublicItemAsync(
        Guid itemId,
        CancellationToken cancellationToken = default
    )
    {
        var item = await ResolveItemAsync(itemId, useTracking: false, cancellationToken);
        return item is null
            ? null
            : await ProjectPublicItems(_db.CertificationItems.AsNoTracking().Where(candidate => candidate.Id == item.Id))
                .FirstOrDefaultAsync(cancellationToken);
    }

    private IQueryable<CertificationItemPublicResponse> ProjectPublicItems(
        IQueryable<CertificationItem> query
    )
    {
        return query.Where(item => !item.IsDeleted).Select(item => new CertificationItemPublicResponse(
            item.PublicId,
            _db.CertificationCampaigns.IgnoreQueryFilters().Where(entity => entity.Id == item.CertificationCampaignId).Select(entity => entity.PublicId).First(),
            _db.CertificationCampaignRuns.IgnoreQueryFilters().Where(entity => entity.Id == item.CertificationCampaignRunId).Select(entity => entity.PublicId).First(),
            item.PersonId.HasValue
                ? _db.Persons.IgnoreQueryFilters().Where(entity => entity.Id == item.PersonId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            item.AccountId.HasValue
                ? _db.Accounts.IgnoreQueryFilters().Where(entity => entity.Id == item.AccountId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            item.TechnicalPlatformId.HasValue
                ? _db.TechnicalPlatforms.IgnoreQueryFilters().Where(entity => entity.Id == item.TechnicalPlatformId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            item.BusinessApplicationId.HasValue
                ? _db.BusinessApplications.IgnoreQueryFilters().Where(entity => entity.Id == item.BusinessApplicationId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            item.TechnicalRoleId.HasValue
                ? _db.TechnicalRoles.IgnoreQueryFilters().Where(entity => entity.Id == item.TechnicalRoleId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            item.TechnicalPermissionId.HasValue
                ? _db.TechnicalPermissions.IgnoreQueryFilters().Where(entity => entity.Id == item.TechnicalPermissionId.Value).Select(entity => (Guid?)entity.PublicId).FirstOrDefault()
                : null,
            _db.AccessDeviations.IgnoreQueryFilters()
                .Where(entity => entity.CertificationItemId == item.Id)
                .Select(entity => (Guid?)entity.PublicId)
                .FirstOrDefault(),
            item.SequenceNumber,
            item.AccessKind,
            item.CanonicalAccessKey,
            item.AccessCode,
            item.AccessDisplayName,
            item.AccessComparisonResult,
            item.IsExpectedAccess,
            item.IsObservedAccess,
            item.ExpectedAccessSourcesJson,
            item.ObservedAccessSourcesJson,
            item.AccessEvaluationEvidenceJson,
            item.FulfillmentTargetSnapshotJson,
            item.EffectiveCapabilitiesSnapshotJson,
            item.TechnicalRoleResolutionSnapshotJson,
            item.EvaluationExplanation,
            item.EvaluatedAt,
            item.EvaluationVersion,
            item.Criticality,
            item.EvidencePackageItemReference,
            item.CreatedAt));
    }

    private async Task<CertificationCampaign?> ChangeCampaignStatusAsync(
        Guid id,
        string status,
        string message,
        CancellationToken cancellationToken
    )
    {
        var campaign = await ResolveCampaignAsync(id, cancellationToken);
        if (campaign is null)
        {
            return null;
        }
        campaign.Status = status;
        await LogAsync(campaign.Id, status, message, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return campaign;
    }

    private async Task<CertificationCampaign?> ResolveCampaignAsync(
        Guid publicId,
        CancellationToken cancellationToken,
        bool includeDeleted = false
    )
    {
        var administrator = (await new ResourcePermissionEvaluator(_db, _currentSysUser)
            .ReadCurrentAsync(cancellationToken)).Contains(CertificationCampaignPermissions.ReadAcrossCompanies, StringComparer.Ordinal);
        var actorCompanyId = administrator ? null : await ResolveActorCompanyIdAsync(cancellationToken);
        if (!administrator && !actorCompanyId.HasValue)
        {
            return null;
        }

        var campaigns = _db.CertificationCampaigns.AsQueryable();
        if (includeDeleted) campaigns = campaigns.IgnoreQueryFilters();
        return await campaigns.FirstOrDefaultAsync(
            campaign => campaign.PublicId == publicId
                        && (administrator || campaign.CompanyId == actorCompanyId),
            cancellationToken);
    }

    private async Task<CertificationItem?> ResolveItemAsync(
        Guid publicId,
        bool useTracking,
        CancellationToken cancellationToken
    )
    {
        var administrator = (await new ResourcePermissionEvaluator(_db, _currentSysUser)
            .ReadCurrentAsync(cancellationToken)).Contains(CertificationCampaignPermissions.ReadAcrossCompanies, StringComparer.Ordinal);
        var actorCompanyId = administrator ? null : await ResolveActorCompanyIdAsync(cancellationToken);
        if (!administrator && !actorCompanyId.HasValue)
        {
            return null;
        }

        var items = useTracking ? _db.CertificationItems : _db.CertificationItems.AsNoTracking();
        return await (
                from item in items
                join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                    on item.CertificationCampaignId equals campaign.Id
                where !item.IsDeleted && item.PublicId == publicId
                      && (administrator || campaign.CompanyId == actorCompanyId)
                select item)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<long?> ResolveActorCompanyIdAsync(
        CancellationToken cancellationToken
    )
    {
        if (!_currentSysUser.SysUserPublicId.HasValue)
        {
            return null;
        }
        return await (
                from user in _db.SysUsers.AsNoTracking()
                join person in _db.Persons.AsNoTracking() on user.PersonId equals person.Id
                where user.PublicId == _currentSysUser.SysUserPublicId.Value
                      && user.IsActive
                      && !user.IsDeleted
                      && !person.IsDeleted
                select person.CompanyId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<long?> ResolveCurrentSysUserIdAsync(
        CancellationToken cancellationToken
    )
    {
        if (_currentSysUser.SysUserPublicId is null)
        {
            return null;
        }
        return await _db.SysUsers.AsNoTracking()
            .Where(x => x.PublicId == _currentSysUser.SysUserPublicId.Value && x.IsActive && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<long> ResolveCertifierSysUserIdAsync(
        long? ownerPersonId,
        CancellationToken cancellationToken
    )
    {
        if (!ownerPersonId.HasValue)
        {
            throw new InvalidOperationException("La campaña requiere una Identidad responsable antes de poder certificarse.");
        }

        var activeEmploymentStatuses = new[]
        {
            "Active", "Activo", "Activa", "Enabled", "Habilitado", "Alta", "Current", "Vigente"
        };
        var isActivePerson = await _db.Persons.AsNoTracking()
            .AnyAsync(
                x => !x.IsDeleted
                    && x.Id == ownerPersonId.Value
                    && activeEmploymentStatuses.Contains(x.EmploymentStatus ?? string.Empty),
                cancellationToken);
        if (!isActivePerson)
        {
            throw new InvalidOperationException("La Identidad responsable no está activa y no puede certificar.");
        }

        var sysUserIds = await _db.SysUsers.AsNoTracking()
            .Where(x => !x.IsDeleted && x.IsActive && x.PersonId == ownerPersonId.Value)
            .Select(x => x.Id)
            .Take(2)
            .ToListAsync(cancellationToken);

        return sysUserIds.Count switch
        {
            1 => sysUserIds[0],
            0 => throw new InvalidOperationException("La Identidad responsable no tiene un Usuario del Sistema activo asociado y no puede certificar."),
            _ => throw new InvalidOperationException("La Identidad responsable tiene más de un Usuario del Sistema activo asociado; corrija la vinculación antes de certificar.")
        };
    }

    private async Task LogAsync(
        long campaignId,
        string stage,
        string message,
        CancellationToken cancellationToken,
        long? campaignRunId = null
    )
    {
        _db.CertificationCampaignEvents.Add(new CertificationCampaignEvent { CertificationCampaignId = campaignId, CertificationCampaignRunId = campaignRunId, Stage = stage, Message = message });
        await Task.CompletedTask;
    }

}
