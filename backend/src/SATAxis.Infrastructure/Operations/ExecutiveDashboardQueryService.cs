using SATAxis.Application.Auth;
using SATAxis.Application.Abstractions;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Agile;
using SATAxis.Application.Certification;
using SATAxis.Application.Dashboard;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

/// <summary>
/// Implementación del caso de uso de tablero. Toda la composición de consultas
/// vive fuera de Presentación y utiliza el puerto único de persistencia.
/// </summary>
public sealed class ExecutiveDashboardQueryService : IExecutiveDashboardQueryService
{
    private readonly IApplicationDataSession _db;
    private readonly IAgileGovernanceStore _agile;
    private readonly ILogger<ExecutiveDashboardQueryService> _logger;
    private readonly ICurrentSysUserService? _current;
    private readonly IResourcePermissionEvaluator? _permissions;

    public ExecutiveDashboardQueryService(
        IApplicationDataSession db,
        IAgileGovernanceStore agile,
        ILogger<ExecutiveDashboardQueryService> logger, ICurrentSysUserService? current = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _agile = agile;
        _logger = logger;
        _current = current;
        _permissions = permissions;
    }

    public async Task<object> GetAsync(
        string? range,
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var window = ResolveDashboardRange(range, from, to, now);
        var rangeFrom = window.From;
        var rangeTo = window.To;
        var activeCampaignStatuses = new[] { CertificationCampaignStatuses.Running, CertificationCampaignStatuses.Scheduled, CertificationCampaignStatuses.Paused, CertificationCampaignStatuses.PendingVerification };
        var completedCampaignStatuses = new[] { CertificationCampaignStatuses.Completed };
        var openDeviationStatuses = new[] { AccessDeviationStatuses.Open, AccessDeviationStatuses.InReview, AccessDeviationStatuses.PendingRemediation };
        var modelChangeJobTypes = GovernedExecutionQueueJobTypes.All.ToArray();

        var permissions = _permissions is null ? null : await _permissions.ReadCurrentAsync(cancellationToken);
        var maySeeAllCampaigns = permissions is null || permissions.Contains(CertificationCampaignPermissions.ReadRawCatalog, StringComparer.Ordinal);
        var companyId = !maySeeAllCampaigns && _current?.SysUserPublicId is Guid actorId
            ? await (from user in _db.QueryAll<SysUser>()
                     join person in _db.QueryAll<Person>() on user.PersonId equals person.Id
                     where user.PublicId == actorId && user.IsActive && !user.IsDeleted && !person.IsDeleted
                     select person.CompanyId).FirstOrDefaultAsync(cancellationToken) : null;
        var visibleCampaigns = _db.QueryAll<CertificationCampaign>().Where(campaign =>
            maySeeAllCampaigns || companyId.HasValue && campaign.CompanyId == companyId);
        var visibleCampaignIds = visibleCampaigns.Select(campaign => campaign.Id);
        var visibleRuns = _db.QueryAll<CertificationCampaignRun>().Where(run => visibleCampaignIds.Contains(run.CertificationCampaignId));
        var visibleItems = _db.QueryAll<CertificationItem>().Where(item => visibleCampaignIds.Contains(item.CertificationCampaignId));

        IQueryable<CertificationCampaign> campaignRangeQuery = visibleCampaigns
            .Where(x => !x.IsDeleted && !x.CreationPending && ((x.UpdatedAt ?? x.CreatedAt) >= rangeFrom && (x.UpdatedAt ?? x.CreatedAt) < rangeTo));
        IQueryable<CertificationItem> itemRangeQuery = visibleItems
            .Where(x => !x.IsDeleted && ((x.UpdatedAt ?? x.CreatedAt) >= rangeFrom && (x.UpdatedAt ?? x.CreatedAt) < rangeTo));
        IQueryable<CertificationCampaignRun> runRangeQuery = visibleRuns
            .Where(x => !x.IsDeleted && x.StartedAt >= rangeFrom && x.StartedAt < rangeTo);
        IQueryable<AccessRemediationTask> remediationRangeQuery = _db.QueryAll<AccessRemediationTask>()
            .Where(x => !x.IsDeleted && ((x.UpdatedAt ?? x.CreatedAt) >= rangeFrom && (x.UpdatedAt ?? x.CreatedAt) < rangeTo));
        var requests = _db.QueryAll<ModelChangeRequest>().Where(x => !x.IsDeleted);
        var modelChangeRangeQuery = _db.QueryAll<ExecutionQueueItem>()
            .Where(x => !x.IsDeleted && modelChangeJobTypes.Contains(x.JobType)
                && ((x.UpdatedAt ?? x.CreatedAt) >= rangeFrom && (x.UpdatedAt ?? x.CreatedAt) < rangeTo)
                && !requests.Any(r => r.ExecutionQueueItemId == x.Id))
            .Select(x => x.Status)
            .Concat(requests.Where(x => (x.UpdatedAt ?? x.CreatedAt) >= rangeFrom && (x.UpdatedAt ?? x.CreatedAt) < rangeTo)
                .Select(x => x.Status));
        var canReadConnectorRuns = permissions is null || permissions.Contains(ConnectorPermissions.ReadExecutionDetails, StringComparer.Ordinal);
        IQueryable<ConnectorRun> connectorRunRangeQuery = _db.QueryAll<ConnectorRun>()
            .Where(x => canReadConnectorRuns && !x.IsDeleted && x.StartedAt >= rangeFrom && x.StartedAt < rangeTo);
        IQueryable<ScheduledJobRun> scheduledRunRangeQuery = _db.QueryAll<ScheduledJobRun>()
            .Where(x => !x.IsDeleted && x.StartedAt >= rangeFrom && x.StartedAt < rangeTo);

        var campaignCount = await campaignRangeQuery.LongCountAsync(cancellationToken);
        var campaignsActive = await campaignRangeQuery.LongCountAsync(x => activeCampaignStatuses.Contains(x.Status), cancellationToken);
        var campaignsCompleted = await campaignRangeQuery.LongCountAsync(x => completedCampaignStatuses.Contains(x.Status), cancellationToken);
        var runsPendingVerification = await runRangeQuery.LongCountAsync(x => x.Status == CertificationCampaignRunStatuses.PendingVerification, cancellationToken);
        var certificationRunsRunning = await runRangeQuery.LongCountAsync(x => x.Status == CertificationCampaignRunStatuses.Running, cancellationToken);
        var verifiedRuns = await runRangeQuery.LongCountAsync(x => x.Status == CertificationCampaignRunStatuses.Verified, cancellationToken);
        var pendingDeviations = _db.QueryAll<AccessDeviationCase>().Where(x => !x.IsDeleted && openDeviationStatuses.Contains(x.Status));
        var deviationsOpen = await pendingDeviations.LongCountAsync(cancellationToken);
        var accessDeviationsOpen = await pendingDeviations.LongCountAsync(x => x.Category == "Access", cancellationToken);
        var accountFindingResults = new[] { CertificationAccessComparisonResults.Missing, CertificationAccessComparisonResults.Excess,
            CertificationAccessComparisonResults.Forbidden, CertificationAccessComparisonResults.Orphan, CertificationAccessComparisonResults.Unmapped,
            AccessDeviationTypes.MissingRecipientAccount, AccessDeviationTypes.AmbiguousRecipientAccount };
        var accountDeviationsOpen = await pendingDeviations.LongCountAsync(x => x.Category == "Account"
            && accountFindingResults.Contains(x.ComparisonResult), cancellationToken);
        var deviationsCritical = await pendingDeviations.LongCountAsync(x => x.Severity == "Critical" || x.Severity == "High", cancellationToken);
        var connectorCount = await _db.QueryAll<Connector>().LongCountAsync(x => !x.IsDeleted, cancellationToken);
        var connectorRunCount = await connectorRunRangeQuery.LongCountAsync(cancellationToken);
        var accessOperationStatusCounts = await remediationRangeQuery
            .GroupBy(x => x.Status)
            .Select(group => new { Status = group.Key, Count = group.LongCount() })
            .ToDictionaryAsync(row => row.Status, row => row.Count, cancellationToken);
        var modelChangeStatusCounts = await modelChangeRangeQuery
            .GroupBy(status => status)
            .Select(group => new { Status = group.Key, Count = group.LongCount() })
            .ToDictionaryAsync(row => row.Status, row => row.Count, cancellationToken);
        var accessOperationsPipeline = DashboardTaskPipelineFactory.CreateAccessOperations(accessOperationStatusCounts);
        var modelChangesPipeline = DashboardTaskPipelineFactory.CreateModelChanges(modelChangeStatusCounts);
        var taskProgress = new DashboardTaskProgress(accessOperationsPipeline, modelChangesPipeline);
        var remediationCount = accessOperationsPipeline.Total;
        var remediationsPending = accessOperationsPipeline.Pending
            + accessOperationsPipeline.Running
            + accessOperationsPipeline.Verifying;
        var remediationsClosed = accessOperationsPipeline.Completed;
        var applicationCount = await _db.QueryAll<BusinessApplication>().LongCountAsync(x => !x.IsDeleted, cancellationToken);
        var technicalPlatformCount = await _db.QueryAll<TechnicalPlatform>().LongCountAsync(x => !x.IsDeleted, cancellationToken);
        var activeEmploymentStatuses = ActiveEmploymentStatuses;
        var personCount = await _db.QueryAll<Person>().LongCountAsync(x => !x.IsDeleted, cancellationToken);
        var activePersonCount = await _db.QueryAll<Person>().LongCountAsync(x => !x.IsDeleted && activeEmploymentStatuses.Contains(x.EmploymentStatus ?? string.Empty), cancellationToken);
        var inactivePersonCount = Math.Max(0, personCount - activePersonCount);
        var accountCount = await _db.QueryAll<Account>().LongCountAsync(x => !x.IsDeleted, cancellationToken);
        var privilegedAccountCount = await _db.QueryAll<Account>().LongCountAsync(x => !x.IsDeleted && x.IsPrivileged, cancellationToken);
        var orphanAccountCount = await _db.QueryAll<Account>().LongCountAsync(x => !x.IsDeleted && !x.PersonId.HasValue, cancellationToken);
        var roleCount = await _db.QueryAll<TechnicalRole>().LongCountAsync(x => !x.IsDeleted, cancellationToken);
        var permissionCount = await _db.QueryAll<TechnicalPermission>().LongCountAsync(x => !x.IsDeleted, cancellationToken);
        var criticalPermissionCount = await _db.QueryAll<TechnicalPermission>().LongCountAsync(x => !x.IsDeleted && (x.Criticality == "Critical" || x.Criticality == "Crítico" || x.Criticality == "Critico" || x.Criticality == "High"), cancellationToken);
        var accountsWithoutPerson = await _db.QueryAll<Account>().LongCountAsync(x => !x.IsDeleted && !x.PersonId.HasValue, cancellationToken);
        var systemsWithoutOwner = await _db.QueryAll<TechnicalPlatform>().LongCountAsync(x => !x.IsDeleted && !x.FunctionalOwnerPersonId.HasValue && !x.TechnicalOwnerPersonId.HasValue && !x.SecurityOwnerPersonId.HasValue, cancellationToken)
            + await _db.QueryAll<BusinessApplication>().LongCountAsync(x => !x.IsDeleted && !x.FunctionalOwnerPersonId.HasValue && !x.TechnicalOwnerPersonId.HasValue, cancellationToken);

        var tribesActive = 0;
        var squadsActive = 0;
        var tribeAssignments = 0;
        try
        {
            var agileCounters = await _agile.GetDashboardCountersAsync(cancellationToken);
            tribesActive = agileCounters.ActiveTribes;
            squadsActive = agileCounters.ActiveSquads;
            tribeAssignments = agileCounters.AssignedPeople;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Dashboard: agile metrics not available yet.");
        }

        var campaignRowsRaw = await visibleCampaigns
            .Where(x => !x.IsDeleted && ((x.UpdatedAt ?? x.CreatedAt) >= rangeFrom && (x.UpdatedAt ?? x.CreatedAt) < rangeTo))
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Take(80)
            .Select(x => new
            {
                x.Id,
                x.PublicId,
                x.Code,
                x.Name,
                x.Type,
                x.Status,
                x.StartDate,
                x.EndDate,
                x.CreatedAt,
                x.UpdatedAt
            })
            .ToListAsync(cancellationToken);

        var campaignRows = campaignRowsRaw
            .GroupBy(x => string.IsNullOrWhiteSpace(x.Name) ? x.Code : x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(12)
            .ToList();

        var campaignIds = campaignRows.Select(x => x.Id).ToList();
        var campaignRunRows = campaignIds.Count == 0
            ? new List<CampaignRunReference>()
            : await _db.QueryAll<CertificationCampaignRun>()
                .Where(x => !x.IsDeleted && campaignIds.Contains(x.CertificationCampaignId))
                .OrderByDescending(x => x.StartedAt)
                .ThenByDescending(x => x.Id)
                .Select(x => new CampaignRunReference
                {
                    CampaignId = x.CertificationCampaignId,
                    RunId = x.Id
                })
                .ToListAsync(cancellationToken);
        var latestRunByCampaign = campaignRunRows
            .GroupBy(x => x.CampaignId)
            .ToDictionary(group => group.Key, group => group.First().RunId);
        var latestRunIds = latestRunByCampaign.Values.ToList();
        var itemStatsQuery = visibleItems
                .Where(x => !x.IsDeleted && latestRunIds.Contains(x.CertificationCampaignRunId))
                .GroupBy(x => new { x.CertificationCampaignRunId, x.CertificationCampaignId })
                .Select(g => new CampaignItemStats
                {
                    RunId = g.Key.CertificationCampaignRunId,
                    Total = g.Count(),
                    Compliant = g.Count(x => x.AccessComparisonResult == CertificationAccessComparisonResults.Compliant),
                    Findings = g.Count(x => x.AccessComparisonResult != CertificationAccessComparisonResults.Compliant
                                             && x.AccessComparisonResult != CertificationAccessComparisonResults.NotEvaluable),
                    NotEvaluable = g.Count(x => x.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable),
                    HighRisk = g.Count(x => x.Criticality == "High" || x.Criticality == "Critical")
                });
        var itemStatsRows = latestRunIds.Count == 0
            ? new List<CampaignItemStats>()
            : _db is EfApplicationDataSession ef
                ? await SqlServerSerialQuery.ListAsync(ef.Context, itemStatsQuery, cancellationToken)
                : await itemStatsQuery.ToListAsync(cancellationToken);
        var itemStatsByRun = itemStatsRows.ToDictionary(x => x.RunId);

        var campaignCards = campaignRows.Select(row =>
        {
            CampaignItemStats? stats = null;
            if (latestRunByCampaign.TryGetValue(row.Id, out var latestRunId))
            {
                itemStatsByRun.TryGetValue(latestRunId, out stats);
            }
            var total = stats?.Total ?? 0;
            var technicalProgress = total > 0 || row.Status is CertificationCampaignStatuses.PendingVerification or CertificationCampaignStatuses.Completed
                ? 100
                : 0;
            return new
            {
                id = row.PublicId,
                code = row.Code,
                name = row.Name,
                type = row.Type,
                status = row.Status,
                currentStage = CampaignStage(row.Status),
                startDate = row.StartDate,
                endDate = row.EndDate,
                createdAt = row.CreatedAt,
                updatedAt = row.UpdatedAt,
                totalItems = total,
                evaluatedItems = Math.Max(0, total - (stats?.NotEvaluable ?? 0)),
                compliantItems = stats?.Compliant ?? 0,
                findingItems = stats?.Findings ?? 0,
                notEvaluableItems = stats?.NotEvaluable ?? 0,
                highRiskItems = stats?.HighRisk ?? 0,
                technicalProgressPercentage = technicalProgress
            };
        }).ToList();

        var activeCampaigns = campaignCards
            .Where(x => activeCampaignStatuses.Contains(x.status))
            .OrderByDescending(x => x.status == CertificationCampaignStatuses.Running ? 1 : 0)
            .ThenBy(x => x.startDate ?? DateTimeOffset.MaxValue)
            .ToList();

        var activeCertification = activeCampaigns.FirstOrDefault();
        var technicalEvaluationProgress = activeCertification?.technicalProgressPercentage ?? 0;

        var accessRemediationTasks = await _db.QueryAll<AccessRemediationTask>()
            .Where(x => !x.IsDeleted && ((x.UpdatedAt ?? x.CreatedAt) >= rangeFrom && (x.UpdatedAt ?? x.CreatedAt) < rangeTo)
                && x.CertificationCampaignId.HasValue && visibleCampaignIds.Contains(x.CertificationCampaignId.Value))
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Take(12)
            .Select(x => new
            {
                id = x.PublicId,
                x.TaskNumber,
                certificationCampaignId = x.CertificationCampaignId.HasValue
                    ? visibleCampaigns.Where(campaign => campaign.Id == x.CertificationCampaignId.Value).Select(campaign => (Guid?)campaign.PublicId).FirstOrDefault()
                    : null,
                certificationItemId = x.CertificationItemId.HasValue
                    ? visibleItems.Where(item => item.Id == x.CertificationItemId.Value).Select(item => (Guid?)item.PublicId).FirstOrDefault()
                    : null,
                accessDeviationId = x.AccessDeviationId.HasValue
                    ? _db.QueryAll<AccessDeviation>().Where(deviation => deviation.Id == x.AccessDeviationId.Value).Select(deviation => (Guid?)deviation.PublicId).FirstOrDefault()
                    : null,
                x.RemediationType,
                x.Status,
                x.RecommendedAction,
                x.IsAutomatic,
                x.DueDate,
                x.ExecutedAt,
                x.VerifiedAt,
                x.ResultSummary,
                x.EvidenceReference,
                x.ErrorMessage,
                x.CreatedAt,
                x.UpdatedAt
            })
            .ToListAsync(cancellationToken);

        var connectorRuns = await connectorRunRangeQuery
            .OrderByDescending(x => x.StartedAt)
            .ThenByDescending(x => x.Id)
            .Take(12)
            .Select(x => new
            {
                id = x.PublicId,
                x.RunNumber,
                connectorId = _db.QueryAll<Connector>().Where(connector => connector.Id == x.ConnectorId).Select(connector => (Guid?)connector.PublicId).FirstOrDefault(),
                x.Status,
                x.TriggeredBy,
                x.DryRun,
                x.StartedAt,
                x.FinishedAt,
                x.RecordsRead,
                x.RecordsNormalized,
                x.ErrorCount,
                x.WarningCount,
                x.Summary
            })
            .ToListAsync(cancellationToken);

        var connectors = await _db.QueryAll<Connector>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Name)
            .Take(80)
            .Select(x => new
            {
                id = x.PublicId,
                x.Code,
                x.Name,
                Type = x.TechnicalConnection.Type,
                technicalPlatformId = _db.QueryAll<TechnicalPlatform>()
                    .Where(platform => platform.Id == x.TechnicalConnection.TechnicalPlatformId)
                    .Select(platform => (Guid?)platform.PublicId)
                    .FirstOrDefault(),
                x.Status,
                x.ReadOnlyMode,
                x.SupportsRemediation,
                ConfigurationJson = x.OperationalConfigurationJson,
                x.Description
            })
            .ToListAsync(cancellationToken);

        var deviationsByType = await pendingDeviations
            .GroupBy(x => x.ComparisonResult == "Missing" ? AccessDeviationTypes.MissingRequiredAccess
                : x.ComparisonResult == "Excess" || x.ComparisonResult == "Forbidden" ? AccessDeviationTypes.UnauthorizedAccess
                : x.ComparisonResult == "Orphan" ? AccessDeviationTypes.OrphanAccount
                : x.ComparisonResult == "Unmapped" ? AccessDeviationTypes.MatrixMismatch : x.ComparisonResult)
            .Select(g => new { type = g.Key, count = g.Count() })
            .OrderByDescending(x => x.count)
            .ToListAsync(cancellationToken);

        var deviationsBySeverity = await pendingDeviations
            .GroupBy(x => x.Severity)
            .Select(g => new { severity = g.Key, count = g.Count() })
            .OrderByDescending(x => x.count)
            .ToListAsync(cancellationToken);

        var workerThreads = permissions is null || permissions.Contains(WorkerPermissions.ReadSettings, StringComparer.Ordinal) ? await GetIntParameterAsync(new[] { "ExecutionQueueWorkerThreads" }, 0, cancellationToken) : 0;
        var certParallel = permissions is null || permissions.Contains(WorkerPermissions.ReadSettings, StringComparer.Ordinal) ? await GetIntParameterAsync(new[] { "ExecutionQueue.Queue.certification.MaxConcurrency" }, 0, cancellationToken) : 0;
        var remParallel = permissions is null || permissions.Contains(WorkerPermissions.ReadSettings, StringComparer.Ordinal) ? await GetIntParameterAsync(new[] { "ExecutionQueue.Queue.platform-remediation.MaxConcurrency" }, 0, cancellationToken) : 0;
        var pollingSeconds = permissions is null || permissions.Contains(WorkerPermissions.ReadSettings, StringComparer.Ordinal) ? await GetIntParameterAsync(new[] { "ExecutionQueuePollingSeconds" }, 0, cancellationToken) : 0;
        var lockMinutes = permissions is null || permissions.Contains(WorkerPermissions.ReadSettings, StringComparer.Ordinal) ? await GetIntParameterAsync(new[] { "ExecutionQueueLockMinutes" }, 0, cancellationToken) : 0;
        var queuePaused = await GetBoolParameterAsync(new[] { "ExecutionQueuePaused" }, false, cancellationToken);

        var scheduledJobs = await _db.QueryAll<ScheduledJob>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.IsEnabled ? 0 : 1)
            .ThenBy(x => x.NextRunAt ?? DateTimeOffset.MaxValue)
            .Take(10)
            .Select(x => new
            {
                id = x.PublicId,
                x.Code,
                x.Name,
                x.JobType,
                x.ScheduleType,
                x.IsEnabled,
                x.Status,
                x.LastRunAt,
                x.NextRunAt,
                x.LastResultMessage,
                queueState = queuePaused ? "Cola pausada" : x.IsEnabled ? (x.NextRunAt != null && x.NextRunAt <= now ? "Listo para ejecutar" : "En espera") : "Deshabilitado"
            })
            .ToListAsync(cancellationToken);

        var scheduledJobRuns = await scheduledRunRangeQuery
            .OrderByDescending(x => x.StartedAt)
            .Take(10)
            .Select(x => new
            {
                id = x.PublicId,
                scheduledJobId = _db.QueryAll<ScheduledJob>().Where(job => job.Id == x.ScheduledJobId).Select(job => (Guid?)job.PublicId).FirstOrDefault(),
                x.StartedAt,
                x.FinishedAt,
                x.Status,
                x.ResultMessage
            })
            .ToListAsync(cancellationToken);

        var scheduledErrors = scheduledJobRuns.Where(x => x.Status == "Failed" || (x.ResultMessage ?? string.Empty).Contains("error", StringComparison.OrdinalIgnoreCase)).ToList();
        var connectorErrors = connectorRuns.Where(x => x.Status == ConnectorRunStatuses.Failed || x.ErrorCount > 0).ToList();
        var remediationErrors = accessRemediationTasks.Where(x => x.Status == AccessRemediationStatuses.Failed || !string.IsNullOrWhiteSpace(x.ErrorMessage)).ToList();

        var remediationProgress = accessOperationsPipeline.CompletionPercentage;

        return new
        {
            status = "OK",
            source = "EnterpriseDashboard",
            generatedAtUtc = now,
            range = new { key = window.Key, label = window.Label, from = rangeFrom, to = rangeTo },

            activeCampaigns,
            campaigns = campaignCards,
            scheduledCampaigns = scheduledJobs,
            scheduledJobs,
            scheduledJobRuns,
            accessRemediationTasks,
            connectorRuns,
            connectors,
            deviationsByType,
            deviationsBySeverity,
            accessTaskProgress = taskProgress,
            recentActivity = connectorRuns.Take(5),
            alerts = deviationsBySeverity.Where(x => x.severity == "Critical" || x.severity == "High"),

            activeCertification,

            kpis = new
            {
                campaignsActive,
                campaignsTotal = campaignCount,
                campaignsCompleted,
                certificationsExecuted = verifiedRuns,
                certificationExecutions = verifiedRuns + runsPendingVerification,
                certificationRunsRunning,
                technicalEvaluationProgress,
                runsPendingVerification,
                deviationsOpen,
                accessDeviationsOpen,
                accountDeviationsOpen,
                deviationsCritical,
                connectorsDefined = connectorCount,
                connectorRuns = connectorRunCount,
                remediationsTotal = remediationCount,
                remediationsPending,
                remediationsClosed,
                remediationProgress,
                personsTotal = personCount,
                personsActive = activePersonCount,
                personsInactive = inactivePersonCount,
                tribesActive,
                squadsActive,
                tribeAssignments,
                accountsTotal = accountCount,
                privilegedAccounts = privilegedAccountCount,
                orphanAccounts = orphanAccountCount,
                rolesTotal = roleCount,
                permissionsTotal = permissionCount,
                criticalPermissions = criticalPermissionCount,
                technicalPlatformsTotal = technicalPlatformCount,
                applicationsTotal = applicationCount,
                generatedAtUtc = now,
                rangeKey = window.Key,
                rangeLabel = window.Label
            },

            worker = new
            {
                threads = workerThreads,
                certificationParallelExecutions = certParallel,
                remediationParallelExecutions = remParallel,
                pollingSeconds,
                lockMinutes,
                queuePaused
            },

            errors = new
            {
                scheduled = scheduledErrors,
                connectors = connectorErrors,
                accessRemediationTasks = remediationErrors
            },

            metrics = new
            {
                campaignsActive,
                technicalEvaluationProgress,
                runsPendingVerification,
                deviationsOpen,
                deviationsCritical,
                connectorsDefined = connectorCount,
                remediationsPending,
                personsTotal = personCount,
                tribesActive,
                squadsActive
            },

            summary = new
            {
                campaignsActive,
                technicalEvaluationProgress,
                runsPendingVerification,
                deviationsOpen,
                deviationsCritical,
                connectorsDefined = connectorCount,
                remediationsPending,
                personsTotal = personCount,
                tribesActive,
                squadsActive
            },

            people = new
            {
                totalPersons = personCount,
                activePersons = activePersonCount,
                inactivePersons = inactivePersonCount
            },

            access = new
            {
                accounts = accountCount,
                roles = roleCount,
                permissions = permissionCount,
                privilegedAccounts = privilegedAccountCount,
                orphanAccounts = orphanAccountCount,
                criticalPermissions = criticalPermissionCount
            },

            catalog = new
            {
                technicalPlatforms = technicalPlatformCount,
                applications = applicationCount
            },

            dataQuality = new
            {
                accountsWithoutPerson,
                systemsWithoutOwner
            }
        };
    }

    private sealed class CampaignItemStats
    {
        public long RunId { get; set; }
        public int Total { get; set; }
        public int Compliant { get; set; }
        public int Findings { get; set; }
        public int NotEvaluable { get; set; }
        public int HighRisk { get; set; }
    }

    private sealed class CampaignRunReference
    {
        public long CampaignId { get; set; }
        public long RunId { get; set; }
    }


    private static (DateTimeOffset From, DateTimeOffset To, string Key, string Label) ResolveDashboardRange(
        string? range,
        DateTimeOffset? from,
        DateTimeOffset? to,
        DateTimeOffset now
    )
    {
        var key = string.IsNullOrWhiteSpace(range) ? "today" : range.Trim().ToLowerInvariant();
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero);
        if (key == "7d" || key == "week")
        {
            return (today.AddDays(-6), today.AddDays(1), "7d", "Últimos 7 días");
        }
        if (key == "30d" || key == "month")
        {
            return (today.AddDays(-29), today.AddDays(1), "30d", "Últimos 30 días");
        }
        if (key == "all")
        {
            return (new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero), now.AddDays(1), "all", "Histórico");
        }
        if (key == "custom" || from.HasValue || to.HasValue)
        {
            var start = from?.ToUniversalTime() ?? today;
            var end = to?.ToUniversalTime() ?? start.AddDays(1);
            if (end <= start)
            {
                end = start.AddDays(1);
            }
            return (start, end, "custom", "Rango seleccionado");
        }
        return (today, today.AddDays(1), "today", "Hoy");
    }

    private async Task<int> GetIntParameterAsync(
        string key,
        int fallback,
        CancellationToken cancellationToken
    )
    {
        return await GetIntParameterAsync(new[] { key }, fallback, cancellationToken);
    }

    private async Task<int> GetIntParameterAsync(
        IEnumerable<string> keys,
        int fallback,
        CancellationToken cancellationToken
    )
    {
        var normalized = keys
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToLowerInvariant())
            .Distinct()
            .ToList();

        if (normalized.Count == 0)
        {
            return fallback;
        }

        var rows = await _db.QueryAll<SystemParameter>()
            .Where(x => !x.IsDeleted && x.Key != null && normalized.Contains(x.Key.ToLower()))
            .Select(x => new { x.Key, x.Value })
            .ToListAsync(cancellationToken);

        foreach (var key in normalized)
        {
            var raw = rows.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase))?.Value;
            if (TryParsePositiveInt(raw, out var parsed))
            {
                return parsed;
            }
        }

        return fallback;
    }

    private static bool TryParsePositiveInt(
        string? raw,
        out int value
    )
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }
        var normalized = raw.Trim().Replace(',', '.');
        if (int.TryParse(normalized, out var intValue) && intValue > 0)
        {
            value = intValue;
            return true;
        }
        if (decimal.TryParse(normalized, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var decimalValue) && decimalValue > 0)
        {
            value = (int)Math.Round(decimalValue);
            return value > 0;
        }
        return false;
    }

    private static readonly string[] ActiveEmploymentStatuses =
    {
        "Active", "Activo", "Activa", "Enabled", "Habilitado", "Alta", "Current", "Vigente"
    };

    private async Task<bool> GetBoolParameterAsync(
        IEnumerable<string> keys,
        bool fallback,
        CancellationToken cancellationToken
    )
    {
        foreach (var key in keys)
        {
            var value = await GetBoolParameterAsync(key, fallback, cancellationToken);
            if (value != fallback)
            {
                return value;
            }
        }
        return fallback;
    }

    private async Task<bool> GetBoolParameterAsync(
        string key,
        bool fallback,
        CancellationToken cancellationToken
    )
    {
        var raw = await _db.QueryAll<SystemParameter>()
            .Where(x => !x.IsDeleted && x.Key == key)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }
        return raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1" || raw.Equals("si", StringComparison.OrdinalIgnoreCase) || raw.Equals("sí", StringComparison.OrdinalIgnoreCase);
    }

    private static string CampaignStage(
        string? status
    )
    {
        return status switch
        {
            CertificationCampaignStatuses.Running => "En ejecución",
            CertificationCampaignStatuses.Scheduled => "Programada",
            CertificationCampaignStatuses.Paused => "Pausada",
            CertificationCampaignStatuses.Completed => "Completada",
            CertificationCampaignStatuses.Failed => "Con error",
            CertificationCampaignStatuses.Cancelled => "Cancelada",
            _ => "Disponible"
        };
    }

    private static string QuoteName(
        string name
    )
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Invalid SQL name.", nameof(name));
        }
        foreach (var ch in name)
        {
            if (!(char.IsLetterOrDigit(ch) || ch == '_'))
            {
                throw new ArgumentException("Invalid SQL name.", nameof(name));
            }
        }
        return "[" + name.Replace("]", "]]" ) + "]";
    }
}
