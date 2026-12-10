using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using static SATAxis.Infrastructure.Operations.FormalOrganizationLifecycleService;

namespace SATAxis.Infrastructure.Operations;

internal static class PersonLifecycleImpact
{
    internal static string Describe(IReadOnlyList<LifecycleBlocker> blockers)
    {
        var categories = blockers.Select(blocker => blocker.Entity switch
        {
            nameof(OrganizationUnit) => "Unidades Organizativas",
            nameof(Position) => "Posiciones Laborales",
            nameof(BusinessApplication) => "Aplicaciones",
            nameof(TechnicalPlatform) => "Plataformas Técnicas",
            nameof(Connector) => "Conectores",
            nameof(AgileTribe) => "Tribes",
            nameof(AgileSquad) => "Squads",
            nameof(AgileChapter) => "Chapters",
            nameof(AgileGuild) => "Guilds",
            nameof(SecurityMatrix) => "Matrices de Seguridad",
            nameof(CertificationCampaign) => "Campañas de certificación",
            nameof(CertificationCampaignRun) => "Ejecuciones de certificación pendientes",
            nameof(ActionGovernancePolicy) => "Políticas de cambios",
            nameof(AccessGovernancePolicy) => "Políticas de accesos",
            nameof(ApprovalWorkflow) => "Solicitudes pendientes de aprobación",
            nameof(AccessRemediationTask) => "Tareas de remediación abiertas",
            nameof(SystemParameter) => "Responsable técnico general de avisos",
            _ => blocker.Entity
        }).Distinct();
        return $"La Identidad tiene responsabilidades o designaciones en {string.Join(", ", categories)}.";
    }

    internal static async Task<List<LifecycleBlocker>> ReadAssignmentsAsync(
        SataxisDbContext db, Person person, CancellationToken cancellationToken)
    {
        var today = DateTime.UtcNow.Date;
        var openCampaignStatuses = new[]
        {
            CertificationCampaignStatuses.Draft,
            CertificationCampaignStatuses.Scheduled,
            CertificationCampaignStatuses.Running,
            CertificationCampaignStatuses.Paused,
            CertificationCampaignStatuses.PendingVerification
        };
        var blockers = new List<LifecycleBlocker>();

        await AddBlockerAsync(blockers, "TechnicalPlatform", "TechnicalOwnerPersonId",
            db.TechnicalPlatforms.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.TechnicalOwnerPersonId == person.Id)
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "TechnicalPlatform", "FunctionalOwnerPersonId",
            db.TechnicalPlatforms.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.FunctionalOwnerPersonId == person.Id)
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "TechnicalPlatform", "SecurityOwnerPersonId",
            db.TechnicalPlatforms.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.SecurityOwnerPersonId == person.Id)
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "BusinessApplication", "FunctionalOwnerPersonId",
            db.BusinessApplications.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.FunctionalOwnerPersonId == person.Id)
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "BusinessApplication", "TechnicalOwnerPersonId",
            db.BusinessApplications.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.TechnicalOwnerPersonId == person.Id)
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(Connector), nameof(Connector.TechnicalOwnerPersonId),
            db.Connectors.Where(x => x.TechnicalOwnerPersonId == person.Id).Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(Position), nameof(Position.ResponsiblePersonId),
            db.Positions.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ResponsiblePersonId == person.Id)
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(OrganizationUnit), nameof(OrganizationUnit.ResponsiblePersonId),
            db.OrganizationUnits.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ResponsiblePersonId == person.Id)
                .Select(x => x.Id), cancellationToken);

        await AddBlockerAsync(blockers, "AgileTribe", "TribeOwnerPersonId",
            db.AgileTribes.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.TribeOwnerPersonId == person.Id
                    && (!x.EndDate.HasValue || x.EndDate >= today))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "AgileSquad", "ProductOwnerPersonId",
            db.AgileSquads.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ProductOwnerPersonId == person.Id
                    && (!x.EndDate.HasValue || x.EndDate >= today))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "AgileSquad", "TechnicalLeadPersonId",
            db.AgileSquads.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.TechnicalLeadPersonId == person.Id
                    && (!x.EndDate.HasValue || x.EndDate >= today))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "AgileSquad", "FunctionalOwnerPersonId",
            db.AgileSquads.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.FunctionalOwnerPersonId == person.Id
                    && (!x.EndDate.HasValue || x.EndDate >= today))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "AgileChapter", "ChapterLeadPersonId",
            db.AgileChapters.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ChapterLeadPersonId == person.Id)
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "AgileGuild", "CommunityLeadPersonId",
            db.AgileGuilds.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.CommunityLeadPersonId == person.Id)
                .Select(x => x.Id), cancellationToken);

        await AddBlockerAsync(blockers, "CertificationCampaign", "OwnerPersonId",
            db.CertificationCampaigns.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.OwnerPersonId == person.Id && openCampaignStatuses.Contains(x.Status))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, nameof(CertificationCampaignRun), nameof(CertificationCampaignRun.OwnerPersonIdSnapshot),
            db.CertificationCampaignRuns.Where(x => x.OwnerPersonIdSnapshot == person.Id
                && (x.Status == CertificationCampaignRunStatuses.Queued || x.Status == CertificationCampaignRunStatuses.Running
                    || x.Status == CertificationCampaignRunStatuses.Paused || x.Status == CertificationCampaignRunStatuses.PendingVerification))
                .Select(x => x.Id), cancellationToken);
        await AddBlockerAsync(blockers, "SecurityMatrix", "OwnerPersonId",
            db.SecurityMatrices.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.OwnerPersonId == person.Id)
                .Select(x => x.Id), cancellationToken);

        var generalOwner = await db.SystemParameters.Where(x => x.Key == UserNotificationCenterService.GeneralOwnerKey)
            .Select(x => x.Value).SingleOrDefaultAsync(cancellationToken);
        if (Guid.TryParse(generalOwner, out var ownerId) && ownerId == person.PublicId)
            blockers.Add(new(nameof(SystemParameter), UserNotificationCenterService.GeneralOwnerKey, 1));

        var users = db.SysUsers.IgnoreQueryFilters().Where(user => !user.IsDeleted && !user.CreationPending && user.PersonId == person.Id);
        var userIds = (await users.Select(user => user.PublicId).ToArrayAsync(cancellationToken)).ToHashSet();
        if (userIds.Count == 0) return blockers;

        var internalUserIds = users.Select(user => user.Id);
        await AddBlockerAsync(blockers, nameof(AccessRemediationTask), nameof(AccessRemediationTask.ResponsibleSysUserId),
            db.AccessRemediationTasks.Where(task => task.ResponsibleSysUserId.HasValue
                && internalUserIds.Contains(task.ResponsibleSysUserId.Value)
                && task.Status != AccessRemediationStatuses.Rejected && task.Status != AccessRemediationStatuses.Cancelled
                && task.Status != AccessRemediationStatuses.Closed && task.Status != AccessRemediationStatuses.Verified)
                .Select(task => task.Id), cancellationToken);

        var changes = await db.ActionGovernancePolicies.AsNoTracking().Select(policy => new { policy.Code, policy.Flows })
            .ToListAsync(cancellationToken);
        foreach (var policy in changes.Where(policy => HasDirectApprover(policy.Flows.SelectMany(flow => flow.Levels), userIds)))
            blockers.Add(new(nameof(ActionGovernancePolicy), "ApprovalLevels.UserId", 1, $"política de cambios {policy.Code}"));

        var access = await db.AccessGovernancePolicies.AsNoTracking().Select(policy => new { policy.Code, policy.Flows })
            .ToListAsync(cancellationToken);
        foreach (var policy in access.Where(policy => HasDirectApprover(policy.Flows.SelectMany(flow => flow.Levels), userIds)))
            blockers.Add(new(nameof(AccessGovernancePolicy), "ApprovalLevels.UserId", 1, $"política de accesos {policy.Code}"));

        var workflows = await db.ApprovalWorkflows.AsNoTracking().Where(flow => flow.IsCurrent && flow.Status == "Pending")
            .ToListAsync(cancellationToken);
        var candidates = workflows.Where(flow => HasDirectApprover(flow.Levels.Skip(flow.CurrentLevel - 1), userIds)).ToArray();
        var candidateIds = candidates.Select(flow => flow.Id).ToArray();
        var approved = candidateIds.Length == 0 ? null : (await db.ApprovalWorkflowDecisions.AsNoTracking()
            .Where(vote => candidateIds.Contains(vote.ApprovalWorkflowId) && vote.Decision == "Approved" && vote.ObligationId != null)
            .Select(vote => new { vote.ApprovalWorkflowId, vote.ObligationId }).ToArrayAsync(cancellationToken))
            .ToLookup(vote => vote.ApprovalWorkflowId, vote => vote.ObligationId!.Value);
        foreach (var workflow in candidates)
        {
            if (workflow.Resolution is { BlockReason: null } resolution
                && !resolution.Remaining(approved![workflow.Id].ToHashSet()).Any(obligation => obligation.Responsibilities.Count == 0
                    && obligation.UserId is Guid id && userIds.Contains(id)))
                continue;
            blockers.Add(new(nameof(ApprovalWorkflow), "Levels.UserId", 1, workflow.Title));
        }

        var deferred = await db.AccessRemediationTasks.AsNoTracking().Where(AccessRemediationReasonPending.Candidates)
            .Select(task => new { task.TaskNumber, task.OperationReasonContextJson }).ToListAsync(cancellationToken);
        foreach (var task in deferred)
        {
            var levels = OperationReasonContextStorage.Read(task.OperationReasonContextJson)?.DeferredApprovalLevels;
            if (levels is not null && HasDirectApprover(levels, userIds))
                blockers.Add(new(nameof(AccessRemediationTask), "DeferredApprovalLevels.UserId", 1, $"solicitud de acceso {task.TaskNumber}"));
        }
        return blockers;
    }

    private static bool HasDirectApprover(IEnumerable<ApprovalLevelDefinition> levels, IReadOnlySet<Guid> userIds)
        => levels.SelectMany(level => level.ReadApprovers()).Any(approver => approver.UserId is Guid id && userIds.Contains(id));
}
