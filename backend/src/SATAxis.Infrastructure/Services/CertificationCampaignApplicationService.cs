using SATAxis.Application.Auth;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.Configuration;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SqlServerSerialQuery = SATAxis.Infrastructure.Querying.SqlServerSerialQuery;
using SATAxis.Infrastructure.Services.Sap;
using static SATAxis.Application.Certification.CertificationAccessFactBuilder;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Caso de uso productivo de certificación de accesos.
/// Obtiene la política esperada desde posiciones laborales, Roles Técnicos y asignaciones directas aprobadas,
/// la contrasta con la evidencia observada en plataformas y conserva una explicación auditable por ítem.
/// </summary>
public sealed partial class CertificationCampaignApplicationService : ICertificationCampaignApplicationService
{
    private const int DefaultCertificationAnnotationFileSizeMb = 50;
    private const string EmptyTechnicalScopeAccessKind = "__EmptyTechnicalScope";
    private static readonly string[] ActiveCertifierEmploymentStatuses =
    {
        "Active", "Activo", "Activa", "Enabled", "Habilitado", "Alta", "Current", "Vigente"
    };
    private readonly SataxisDbContext _db;
    private readonly CertificationEvaluationEngine _engine;
    private readonly IAuditWriter _audit;
    private readonly IConnectorCaptureService _connectorCapture;
    private readonly IAccessRemediationTaskService _remediation;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly IEffectiveAccessCalculationService _effectiveAccess;
    private readonly ICertificationScopeResolver? _scopeResolver;
    private readonly ISystemTimeZoneProvider _systemTimeZone;
    private readonly IAccessChangeTaskApplicationService? _tasks;
    private readonly AccountDiscoveryService? _accountDiscovery;
    private readonly CertificationEvaluationPersistence _evaluationPersistence;
    private readonly int _maxCertificationAnnotationFileBytes;
    private readonly ILogger<CertificationCampaignApplicationService> _performanceLogger;

    public CertificationCampaignApplicationService(
        SataxisDbContext db,
        CertificationEvaluationEngine engine,
        IAuditWriter audit,
        IConnectorCaptureService connectorCapture,
        IAccessRemediationTaskService remediation,
        ICurrentSysUserService currentSysUser,
        IEffectiveAccessCalculationService? effectiveAccess = null,
        ICertificationScopeResolver? scopeResolver = null,
        IConfiguration? configuration = null,
        ISystemTimeZoneProvider? systemTimeZone = null,
        IAccessChangeTaskApplicationService? tasks = null,
        AccountDiscoveryService? accountDiscovery = null,
        ILogger<CertificationCampaignApplicationService>? performanceLogger = null
    )
    {
        _db = db;
        _evaluationPersistence = new CertificationEvaluationPersistence(db);
        _engine = engine;
        _audit = audit;
        _connectorCapture = connectorCapture;
        _remediation = remediation;
        _currentSysUser = currentSysUser;
        _effectiveAccess = effectiveAccess ?? new EffectiveAccessCalculationService(db);
        _scopeResolver = scopeResolver;
        _systemTimeZone = systemTimeZone ?? new SystemTimeZoneProvider(new EfApplicationDataSession(db));
        _tasks = tasks;
        _accountDiscovery = accountDiscovery;
        _performanceLogger = performanceLogger ?? NullLogger<CertificationCampaignApplicationService>.Instance;
        _maxCertificationAnnotationFileBytes = ResolveCertificationAnnotationFileSize(configuration);
    }

    public async Task<IReadOnlyList<CertificationOwnerOption>> ListEligibleOwnersAsync(
        CancellationToken cancellationToken = default
    )
    {
        var dataSession = new EfApplicationDataSession(_db);
        var ownerService = new CertificationWorkbenchCampaignOwnerService(dataSession, _currentSysUser,
            new CertificationWorkbenchCurrentActorResolver(dataSession, _currentSysUser),
            permissions: new ResourcePermissionEvaluator(_db, _currentSysUser));
        var candidates = await ownerService.FilterSelectableOwnersAsync(_db.Persons.AsNoTracking(), cancellationToken);
        var persons = await candidates
            .Where(person => !person.IsDeleted
                && ActiveCertifierEmploymentStatuses.Contains(person.EmploymentStatus ?? string.Empty)
                && _db.SysUsers.Count(user => !user.IsDeleted && user.IsActive && user.PersonId == person.Id) == 1)
            .OrderBy(person => person.LastName)
            .ThenBy(person => person.FirstName)
            .ThenBy(person => person.EmployeeNumber)
            .Select(person => new
            {
                person.PublicId,
                person.FirstName,
                person.LastName,
                person.Email,
                person.EmployeeNumber
            })
            .ToListAsync(cancellationToken);

        return persons.Select(person => new CertificationOwnerOption(
            person.PublicId,
            string.Join(' ', new[] { person.FirstName, person.LastName }.Where(value => !string.IsNullOrWhiteSpace(value))),
            string.IsNullOrWhiteSpace(person.Email) ? person.EmployeeNumber : person.Email
        )).ToList();
    }

    public async Task<IReadOnlyList<CertificationCampaignSummary>> ListOperationalAsync(
        CancellationToken cancellationToken = default
    )
    {
        using var budget=ReportReadBudget.Begin();
        var campaignQuery = _db.CertificationCampaigns.AsNoTracking();
        var grants = await ReadCertificationGrantsAsync(cancellationToken);
        var administrator = grants.Contains(CertificationCampaignPermissions.ReadAcrossCompanies);
        var actor = _currentSysUser.SysUserPublicId is Guid actorId
            ? await (from user in _db.SysUsers.AsNoTracking()
                     join person in _db.Persons.AsNoTracking() on user.PersonId equals person.Id
                     where user.PublicId == actorId && user.IsActive && !user.IsDeleted && !person.IsDeleted
                     select new { PersonId = (long?)person.Id, person.CompanyId, person.EmploymentStatus }).FirstOrDefaultAsync(cancellationToken)
            : null;
        var activeActor = actor is not null && PersonEmploymentStatuses.IsActive(actor.EmploymentStatus) ? actor : null;
        var actorPersonId = activeActor?.PersonId;
        var actorCompanyId = activeActor?.CompanyId;
        if (!administrator)
        {
            if (!actorCompanyId.HasValue) return [];
            campaignQuery = campaignQuery.Where(campaign => campaign.CompanyId == actorCompanyId);
        }

        var campaigns = await campaignQuery
            .OrderByDescending(x => x.LastExecutedAt ?? x.CreatedAt)
            .ToListAsync(cancellationToken);
        var campaignIds = campaigns.Select(x => x.Id).ToArray();
        var lastRuns = await _db.CertificationCampaignRuns.AsNoTracking()
            .Where(x => campaignIds.Contains(x.CertificationCampaignId))
            .OrderByDescending(x => x.StartedAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        var campaignByRunId = lastRuns.ToDictionary(x => x.Id, x => x.CertificationCampaignId);
        var campaignRunIds = campaignByRunId.Keys.ToArray();
        var campaignsWithActiveExecution = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && (x.JobType == CertificationCampaignQueueJobTypes.Execute
                            || x.JobType == CertificationCampaignQueueJobTypes.RetryFailedSources
                            || x.JobType == CertificationCampaignQueueJobTypes.RemediateRun)
                        && x.EntityId.HasValue
                        && ((x.EntityType == nameof(CertificationCampaign) && campaignIds.Contains(x.EntityId.Value))
                            || (x.EntityType == nameof(CertificationCampaignRun) && campaignRunIds.Contains(x.EntityId.Value)))
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .Select(x => new { x.EntityType, EntityId = x.EntityId!.Value })
            .Distinct()
            .ToListAsync(cancellationToken);
        var campaignsWithActiveExecutionSet = campaignsWithActiveExecution
            .Select(x => x.EntityType == nameof(CertificationCampaignRun) ? campaignByRunId[x.EntityId] : x.EntityId).ToHashSet();
        var governedOperationsByCampaign = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.CertificationCampaignEntityType,
            campaigns.ToDictionary(campaign => campaign.Id, campaign => campaign.PublicId),
            cancellationToken);
        var pendingOperationsByCampaign = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(CertificationCampaign),
            campaigns.ToDictionary(campaign => campaign.Id, campaign => campaign.PublicId), governedOperationsByCampaign, cancellationToken);
        var lastByCampaign = lastRuns.GroupBy(x => x.CertificationCampaignId).ToDictionary(x => x.Key, x => x.First());
        var currentResultByCampaign = lastRuns
            .Where(run => run.Status == CertificationCampaignRunStatuses.PendingVerification
                          || run.Status == CertificationCampaignRunStatuses.Verified)
            .GroupBy(run => run.CertificationCampaignId)
            .ToDictionary(group => group.Key, group => group.First());
        var deviationRunIds = lastByCampaign.Values
            .Concat(currentResultByCampaign.Values)
            .Select(run => run.Id)
            .Distinct()
            .ToArray();
        var findingResults = new[]
        {
            CertificationAccessComparisonResults.Missing,
            CertificationAccessComparisonResults.Excess,
            CertificationAccessComparisonResults.Forbidden,
            CertificationAccessComparisonResults.Orphan,
            CertificationAccessComparisonResults.Unmapped
        };
        var deviationCounts = deviationRunIds.Length == 0
            ? new Dictionary<long, int>()
            : await _db.CertificationItems.AsNoTracking()
                .Where(item => deviationRunIds.Contains(item.CertificationCampaignRunId)
                               && findingResults.Contains(item.AccessComparisonResult))
                .GroupBy(item => item.CertificationCampaignRunId)
                .Select(group => new { RunId = group.Key, Count = group.Count() })
                .ToDictionaryAsync(row => row.RunId, row => row.Count, cancellationToken);

        return campaigns.Select(campaign =>
        {
            lastByCampaign.TryGetValue(campaign.Id, out var run);
            currentResultByCampaign.TryGetValue(campaign.Id, out var currentResultRun);
            var sameCompany = actorCompanyId.HasValue && campaign.CompanyId == actorCompanyId;
            var canManage = grants.Contains(CertificationCampaignPermissions.ManageAcrossCompanies)
                || sameCompany && (grants.Contains(CertificationCampaignPermissions.ManageWithinCompany) || campaign.OwnerPersonId == actorPersonId);
            var draft = string.Equals(campaign.Status, CertificationCampaignStatuses.Draft, StringComparison.OrdinalIgnoreCase);
            var hasActiveExecution = campaignsWithActiveExecutionSet.Contains(campaign.Id);
            var governedOperations = governedOperationsByCampaign.GetValueOrDefault(campaign.Id) ?? [];
            var activeChange = governedOperations.FirstOrDefault(operation => operation.BlocksEntityOperations);
            var deletion = governedOperations.FirstOrDefault(IsActiveCampaignDeletion);
            var deletionPending = deletion is not null;
            var manageBlockReason = canManage
                ? string.Empty
                : "No tenés permiso para gestionar esta campaña.";
            var deleteBlockReason = !canManage || !grants.Contains(CertificationCampaignPermissions.Delete)
                ? "No tenés permiso para eliminar esta campaña."
                : deletionPending
                    ? "La campaña ya tiene una eliminación pendiente."
                    : activeChange is not null
                        ? "La campaña tiene un cambio gobernado pendiente."
                    : CertificationCampaignDeletionPolicy.GetBlockReason(campaign.Status, campaign.RecurrenceStatus,
                        lastRuns.Any(x => x.CertificationCampaignId == campaign.Id
                            && (x.Status == CertificationCampaignRunStatuses.Running || x.Status == CertificationCampaignRunStatuses.Paused)),
                        hasActiveExecution) ?? string.Empty;
            return ToCampaignSummary(campaign, run) with
            {
                CanManage = canManage,
                ManageBlockReason = manageBlockReason,
                CanEdit = canManage && draft && activeChange is null,
                EditBlockReason = !canManage
                    ? manageBlockReason
                    : deletionPending
                        ? "La campaña tiene una eliminación pendiente y no puede modificarse ni ejecutarse."
                        : activeChange is not null
                            ? "La campaña tiene un cambio gobernado pendiente y no puede modificarse."
                        : draft
                            ? string.Empty
                            : "Sólo se pueden editar campañas en estado Borrador. Creá una nueva versión para conservar la historia.",
                DeletionPending = deletionPending,
                DeletionTaskId = deletion?.TaskId,
                CanDelete = string.IsNullOrEmpty(deleteBlockReason),
                DeleteBlockReason = deleteBlockReason,
                CurrentResultRunId = currentResultRun?.PublicId,
                CurrentResultRunNumber = currentResultRun?.RunNumber ?? string.Empty,
                CurrentResultStartedAt = currentResultRun?.StartedAt,
                CurrentDeviationCount = currentResultRun is null
                    ? 0
                    : deviationCounts.GetValueOrDefault(currentResultRun.Id),
                LastRunDeviationCount = run is null
                    ? 0
                    : deviationCounts.GetValueOrDefault(run.Id),
                GovernedOperations = governedOperations,
                PendingOperations = pendingOperationsByCampaign.GetValueOrDefault(campaign.Id) ?? []
            };
        }).ToList();
    }

    public async Task<CertificationCampaignExecutionPage> ListRunsAsync(
        DateTimeOffset? startedFrom = null,
        DateTimeOffset? startedToExclusive = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null,
        string? search = null,
        string? status = null,
        string? verification = null,
        string? hasDeviations = null,
        string? hasIncidents = null
    )
    {
        var defaultTo = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(1), TimeSpan.Zero);
        var rangeTo = startedToExclusive ?? defaultTo;
        var rangeFrom = startedFrom ?? rangeTo.AddDays(-30);
        if (rangeFrom >= rangeTo)
        {
            throw new ArgumentException("La fecha inicial debe ser anterior a la fecha final del rango de ejecuciones.");
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var campaignQuery = _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters();
        var administrator = await CanReadAcrossCompaniesAsync(cancellationToken);
        if (!administrator)
        {
            var actorCompanyId = _currentSysUser.SysUserPublicId.HasValue
                ? await (from user in _db.SysUsers.AsNoTracking()
                         join person in _db.Persons.AsNoTracking() on user.PersonId equals person.Id
                         where user.PublicId == _currentSysUser.SysUserPublicId.Value && user.IsActive && !user.IsDeleted && !person.IsDeleted
                         select person.CompanyId).FirstOrDefaultAsync(cancellationToken)
                : null;
            if (!actorCompanyId.HasValue)
            {
                return new CertificationCampaignExecutionPage(
                    Array.Empty<CertificationCampaignRunSummary>(), page, pageSize, 0, 0,
                    rangeFrom, rangeTo, 0, 0, 0, 0, 0, 0);
            }
            campaignQuery = campaignQuery.Where(campaign => campaign.CompanyId == actorCompanyId.Value);
        }

        var visibleRuns = _db.CertificationCampaignRuns.AsNoTracking()
            .Where(run => !run.IsDeleted && campaignQuery.Any(campaign => campaign.Id == run.CertificationCampaignId));
        var periodRuns = visibleRuns.Where(run => run.StartedAt >= rangeFrom && run.StartedAt < rangeTo);
        var findingResults = new[]
        {
            CertificationAccessComparisonResults.Missing,
            CertificationAccessComparisonResults.Excess,
            CertificationAccessComparisonResults.Forbidden,
            CertificationAccessComparisonResults.Orphan,
            CertificationAccessComparisonResults.Unmapped
        };
        var runCounts = _db.CertificationItems.AsNoTracking()
            .Where(item => periodRuns.Any(run => run.Id == item.CertificationCampaignRunId))
            .GroupBy(item => item.CertificationCampaignRunId)
            .Select(group => new
            {
                RunId = (long?)group.Key,
                AccessCount = (int?)group.Count(item => item.AccessKind == CertificationAccessKinds.TechnicalRole
                    || item.AccessKind == CertificationAccessKinds.TechnicalPermission),
                CompliantAccessCount = (int?)group.Count(item => (item.AccessKind == CertificationAccessKinds.TechnicalRole
                    || item.AccessKind == CertificationAccessKinds.TechnicalPermission)
                    && item.AccessComparisonResult == CertificationAccessComparisonResults.Compliant),
                DeviationCount = (int?)group.Count(item => findingResults.Contains(item.AccessComparisonResult))
            });
        var query = from run in periodRuns
                          join campaign in campaignQuery on run.CertificationCampaignId equals campaign.Id
                          join counts in runCounts on (long?)run.Id equals counts.RunId into countedRuns
                          from counts in countedRuns.DefaultIfEmpty()
                          let state = run.Status.ToLower()
                          select new
                          {
                              Run = run,
                              CampaignId = campaign.PublicId,
                              CampaignName = campaign.Name,
                              CampaignDeleted = campaign.IsDeleted,
                              CampaignCode = campaign.Code,
                              AccessCount = counts.AccessCount ?? 0,
                              CompliantAccessCount = counts.CompliantAccessCount ?? 0,
                              StatusLabel = state.Contains("scheduled") || state.Contains("program") ? "Programada"
                                  : state.Contains("pendingverification") ? "Pendiente de verificación"
                                  : state.Contains("verified") ? "Verificada"
                                  : state.Contains("completedwithincidents") ? "Finalizada con incidencias"
                                  : state.Contains("noevidence") ? "Finalizada sin evidencia"
                                  : state == "" || state.Contains("draft") || state.Contains("notstarted") || state.Contains("ready") || state.Contains("lista") ? "Lista para ejecutar"
                                  : state.Contains("completed") || state.Contains("finaliz") || state.Contains("closed") || state.Contains("cerrad") ? "Completada"
                                  : state.Contains("running") || state.Contains("ejec") ? "En ejecución"
                                  : state.Contains("pending") || state.Contains("queued") || state.Contains("cola") ? "En espera"
                                  : state.Contains("paused") || state.Contains("disabled") || state.Contains("deshab") ? "Pausada"
                                  : state.Contains("failed") || state.Contains("error") ? "Con error" : run.Status,
                              DeviationCount = counts.DeviationCount ?? 0
                          };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var trimmedSearch = search.Trim();
            query = SqlServerTextSearch.WhereContains(query, trimmedSearch, _db.Database.IsSqlServer(),
                x => x.CampaignName, x => x.CampaignCode, x => x.Run.RunNumber);
        }

        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "all", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedStatus = status.Trim().ToLowerInvariant();
            query = normalizedStatus switch
            {
                "running" => query.Where(x => x.Run.Status == CertificationCampaignRunStatuses.Running || x.Run.Status == CertificationCampaignRunStatuses.Queued),
                "paused" => query.Where(x => x.Run.Status == CertificationCampaignRunStatuses.Paused),
                "pendingverification" => query.Where(x => x.Run.Status == CertificationCampaignRunStatuses.PendingVerification),
                "completed" => query.Where(x => x.Run.Status == CertificationCampaignRunStatuses.Verified || x.Run.Status == "Completed" || x.Run.Status == "CompletedWithIncidents"),
                "failed" => query.Where(x => x.Run.Status == CertificationCampaignRunStatuses.Failed || x.Run.Status == CertificationCampaignRunStatuses.Cancelled),
                _ => query.Where(x => x.Run.Status.ToLower() == normalizedStatus)
            };
        }

        if (!string.IsNullOrWhiteSpace(verification))
        {
            var normalizedVerification = verification.Trim().ToLowerInvariant();
            query = normalizedVerification switch
            {
                "verified" => query.Where(x => x.Run.VerifiedAt != null),
                "unverified" => query.Where(x => x.Run.VerifiedAt == null),
                _ => query
            };
        }

        if (!string.IsNullOrWhiteSpace(hasDeviations))
        {
            var normalizedDeviations = hasDeviations.Trim().ToLowerInvariant();
            query = normalizedDeviations switch
            {
                "with" => query.Where(x => x.DeviationCount > 0),
                "without" => query.Where(x => x.DeviationCount == 0),
                _ => query
            };
        }

        if (!string.IsNullOrWhiteSpace(hasIncidents))
        {
            var normalizedIncidents = hasIncidents.Trim().ToLowerInvariant();
            query = normalizedIncidents switch
            {
                "with" => query.Where(x =>
                    x.Run.NotEvaluableCount > 0
                    || x.Run.UnavailableEvidenceSourceCount > 0
                    || x.Run.Status == "CompletedWithIncidents"
                    || x.Run.Status == "NoEvidence"),
                "without" => query.Where(x =>
                    x.Run.NotEvaluableCount == 0
                    && x.Run.UnavailableEvidenceSourceCount == 0
                    && x.Run.Status != "CompletedWithIncidents"
                    && x.Run.Status != "NoEvidence"),
                _ => query
            };
        }

        var totalCount = await SqlServerSerialQuery.CountAsync(_db, query, cancellationToken);
        var verifiedCount = await SqlServerSerialQuery.CountAsync(_db,
            query.Where(x => x.Run.Status == CertificationCampaignRunStatuses.Verified), cancellationToken);
        var requestedOffset = (long)(page - 1) * pageSize;
        var pageOffset = requestedOffset > int.MaxValue ? int.MaxValue : (int)requestedOffset;
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var ordered = sortBy?.ToLowerInvariant() switch
        {
            "startedat" => descending ? query.OrderByDescending(x => x.Run.StartedAt).ThenBy(x => x.Run.Id) : query.OrderBy(x => x.Run.StartedAt).ThenBy(x => x.Run.Id),
            "finishedat" => descending ? query.OrderBy(x => x.Run.FinishedAt == null).ThenByDescending(x => x.Run.FinishedAt).ThenBy(x => x.Run.Id) : query.OrderBy(x => x.Run.FinishedAt == null).ThenBy(x => x.Run.FinishedAt).ThenBy(x => x.Run.Id),
            "verifiedat" => descending ? query.OrderBy(x => x.Run.VerifiedAt == null).ThenByDescending(x => x.Run.VerifiedAt).ThenBy(x => x.Run.Id) : query.OrderBy(x => x.Run.VerifiedAt == null).ThenBy(x => x.Run.VerifiedAt).ThenBy(x => x.Run.Id),
            "name" or "campaignname" => descending ? query.OrderBy(x => x.CampaignName == "").ThenByDescending(x => x.CampaignName).ThenBy(x => x.Run.Id) : query.OrderBy(x => x.CampaignName == "").ThenBy(x => x.CampaignName).ThenBy(x => x.Run.Id),
            "status" => descending ? query.OrderByDescending(x => x.StatusLabel).ThenBy(x => x.Run.Id) : query.OrderBy(x => x.StatusLabel).ThenBy(x => x.Run.Id),
            "totalitems" => descending ? query.OrderByDescending(x => x.AccessCount).ThenBy(x => x.Run.Id) : query.OrderBy(x => x.AccessCount).ThenBy(x => x.Run.Id),
            "compliantcount" => descending ? query.OrderByDescending(x => x.CompliantAccessCount).ThenBy(x => x.Run.Id) : query.OrderBy(x => x.CompliantAccessCount).ThenBy(x => x.Run.Id),
            "deviationcount" => descending ? query.OrderByDescending(x => x.DeviationCount).ThenBy(x => x.Run.Id) : query.OrderBy(x => x.DeviationCount).ThenBy(x => x.Run.Id),
            _ => query.OrderByDescending(x => x.Run.StartedAt).ThenByDescending(x => x.Run.Id)
        };
        var pageQuery = ordered.Skip(pageOffset).Take(pageSize).Select(x => new CertificationRunSummarySource
        {
            Id = x.Run.Id,
            PublicId = x.Run.PublicId,
            CampaignId = x.CampaignId,
            CampaignName = x.CampaignName,
            CampaignCode = x.CampaignCode,
            CampaignDeleted = x.CampaignDeleted,
            RunNumber = x.Run.RunNumber,
            Status = x.Run.Status,
            StatusLabel = x.StatusLabel,
            StartedAt = x.Run.StartedAt,
            FinishedAt = x.Run.FinishedAt,
            TotalItems = x.Run.TotalItems,
            CompliantCount = x.Run.CompliantCount,
            MissingCount = x.Run.MissingCount,
            ExcessCount = x.Run.ExcessCount,
            OrphanCount = x.Run.OrphanCount,
            ForbiddenCount = x.Run.ForbiddenCount,
            RemediationCount = x.Run.RemediationCount,
            EvaluationVersion = x.Run.EvaluationVersion,
            ErrorMessage = x.Run.ErrorMessage,
            EvaluatedCount = x.Run.EvaluatedCount,
            NotEvaluableCount = x.Run.NotEvaluableCount,
            EvidenceStatus = x.Run.EvidenceStatus,
            AvailableEvidenceSourceCount = x.Run.AvailableEvidenceSourceCount,
            UnavailableEvidenceSourceCount = x.Run.UnavailableEvidenceSourceCount,
            SystemTimeZoneIdSnapshot = x.Run.SystemTimeZoneIdSnapshot,
            VerifiedAt = x.Run.VerifiedAt,
            VerificationComment = x.Run.VerificationComment,
            RowVersion = x.Run.RowVersion,
            ScheduledOccurrenceAt = x.Run.ScheduledOccurrenceAt,
            RecurrenceRevision = x.Run.RecurrenceRevision,
            RetryOfCertificationCampaignRunId = x.Run.RetryOfCertificationCampaignRunId,
            ScopeSnapshotJson = x.Run.ScopeSnapshotJson,
            SummaryJson = x.Run.SummaryJson,
            AccessCount = x.AccessCount,
            CompliantAccessCount = x.CompliantAccessCount,
            DeviationCount = x.DeviationCount,
        });
        // El transporte comprimido conserva los JSON completos para el parser canónico.
        var rows = await ReadRunListPageAsync(pageQuery, cancellationToken);
        var retryRunIds = rows.Where(x => x.RetryOfCertificationCampaignRunId.HasValue)
            .Select(x => x.RetryOfCertificationCampaignRunId!.Value)
            .Distinct()
            .ToArray();
        var retryPublicIds = retryRunIds.Length == 0
            ? new Dictionary<long, Guid>()
            : await _db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters()
                .Where(x => retryRunIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);

        // El estado de evaluación puede publicarse antes de terminar auditoría y cierre del Worker.
        // Conservar también el progreso de trabajos terminados, fallidos o cancelados.
        // La vinculación se resuelve en lote para evitar una consulta por fila.
        var progressRunIds = rows
            .Select(row => row.Id)
            .Distinct()
            .ToArray();
        var progressByRunId = new Dictionary<long, CertificationCampaignRunLiveProgress>();
        if (progressRunIds.Length > 0)
        {
            var startEvents = await _db.CertificationCampaignEvents.AsNoTracking()
                .Where(item => item.CertificationCampaignRunId.HasValue
                    && progressRunIds.Contains(item.CertificationCampaignRunId.Value)
                    && item.Stage == "EvaluationStarted")
                .OrderBy(item => item.Id)
                .Select(item => new
                {
                    RunId = item.CertificationCampaignRunId!.Value,
                    item.DetailsJson
                })
                .ToListAsync(cancellationToken);
            var queueItemIdsByRunId = startEvents
                .GroupBy(item => item.RunId)
                .Select(group => new
                {
                    RunId = group.Key,
                    QueueItemId = ReadRecordedCertificationQueueItemId(group.First().DetailsJson)
                })
                .Where(link => link.QueueItemId.HasValue)
                .ToDictionary(link => link.RunId, link => link.QueueItemId!.Value);
            var activeQueueItemIds = queueItemIdsByRunId.Values.Distinct().ToArray();

            if (activeQueueItemIds.Length > 0)
            {
                var queueItems = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(item => !item.IsDeleted && activeQueueItemIds.Contains(item.PublicId))
                    .Select(item => new
                    {
                        item.PublicId,
                        item.Status,
                        item.ProgressPercent,
                        item.ProgressCurrent,
                        item.ProgressTotal,
                        item.ProgressMessage,
                        item.LastProgressAt,
                        item.PauseRequested,
                        item.CancelRequested,
                        item.ErrorMessage
                    })
                    .ToDictionaryAsync(item => item.PublicId, cancellationToken);

                foreach (var (runId, queueItemId) in queueItemIdsByRunId)
                {
                    if (!queueItems.TryGetValue(queueItemId, out var queueItem)) continue;
                    var overall = ExecutionQueueOverallSummaryFactory.Create(
                        queueItem.Status,
                        queueItem.ProgressPercent,
                        queueItem.ProgressCurrent,
                        queueItem.ProgressTotal,
                        queueItem.ProgressMessage,
                        children: null);
                    progressByRunId[runId] = new CertificationCampaignRunLiveProgress(
                        queueItemId,
                        overall.Status,
                        overall.IsTerminal,
                        overall.ProgressPercent,
                        overall.ProgressCurrent,
                        overall.ProgressTotal,
                        overall.ProgressMessage,
                        ExecutionQueuePublicSerialization.SanitizeText(queueItem.ErrorMessage),
                        queueItem.LastProgressAt, queueItem.PauseRequested, queueItem.CancelRequested);
                }
            }
        }

        var incidentCounts = await ReadRunIncidentCountsAsync(rows.Select(row => row.Id).ToArray(), cancellationToken);
        var pendingByRun = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(CertificationCampaignRun),
            rows.ToDictionary(row => row.Id, row => row.PublicId),
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>(), cancellationToken);
        var summaries = rows.Select(row =>
        {
            progressByRunId.TryGetValue(row.Id, out var progress);
            return CertificationRunSummaryProjector.Project(
                row,
                row.CampaignId,
                row.CampaignName,
                row.AccessCount,
                incidentCounts.GetValueOrDefault(row.Id),
                row.CompliantAccessCount,
                row.CampaignCode) with
            {
                RetryOfRunId = row.RetryOfCertificationCampaignRunId.HasValue
                    ? retryPublicIds.GetValueOrDefault(row.RetryOfCertificationCampaignRunId.Value)
                    : null,
                CampaignDeleted = row.CampaignDeleted,
                DeviationCount = row.DeviationCount,
                ExecutionQueueItemId = progress?.QueueItemId,
                Progress = progress,
                PendingOperations = pendingByRun.GetValueOrDefault(row.Id) ?? []
            };
        }).ToList();

        var runningCount = await SqlServerSerialQuery.CountAsync(_db,
            visibleRuns.Where(run => run.Status == CertificationCampaignRunStatuses.Running), cancellationToken);
        var usableRuns = visibleRuns.Where(run =>
            run.Status == CertificationCampaignRunStatuses.PendingVerification
            || run.Status == CertificationCampaignRunStatuses.Verified);
        var latestUsableRuns = usableRuns
            .Where(run => !usableRuns.Any(later =>
                later.CertificationCampaignId == run.CertificationCampaignId
                && (later.StartedAt > run.StartedAt
                    || later.StartedAt == run.StartedAt && later.Id > run.Id)));
        var currentDeviationCount = await SqlServerSerialQuery.CountAsync(_db, _db.CertificationItems.AsNoTracking().Where(item =>
            latestUsableRuns.Any(run => run.Id == item.CertificationCampaignRunId)
            && findingResults.Contains(item.AccessComparisonResult)),
            cancellationToken);
        var periodDeviationItems = _db.CertificationItems.AsNoTracking().Where(item =>
            query.Any(row => row.Run.Id == item.CertificationCampaignRunId)
            && findingResults.Contains(item.AccessComparisonResult));
        var periodDeviationCount = await SqlServerSerialQuery.CountAsync(_db, periodDeviationItems, cancellationToken);
        var periodHighRiskDeviationCount = await SqlServerSerialQuery.CountAsync(_db, periodDeviationItems.Where(item =>
            item.Criticality == "Critical" || item.Criticality == "High"), cancellationToken);
        var campaignsWithCurrentResultCount = await SqlServerSerialQuery.CountAsync(_db, latestUsableRuns, cancellationToken);
        var executedCampaignCount = await SqlServerSerialQuery.CountAsync(_db,
            visibleRuns.Select(run => run.CertificationCampaignId).Distinct(), cancellationToken);

        return new CertificationCampaignExecutionPage(
            summaries,
            page,
            pageSize,
            totalCount,
            totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (decimal)pageSize),
            rangeFrom,
            rangeTo,
            verifiedCount,
            runningCount,
            currentDeviationCount,
            Math.Max(0, executedCampaignCount - campaignsWithCurrentResultCount),
            periodDeviationCount,
            periodHighRiskDeviationCount);
    }

    public async Task<CertificationCampaignRunSummary?> GetLatestRunForCampaignAsync(
        Guid campaignId,
        DateTimeOffset? startedAfter = null,
        CancellationToken cancellationToken = default
    )
    {
        var campaign = await FindAccessibleCampaignAsync(campaignId, cancellationToken);
        if (campaign is null)
        {
            return null;
        }

        var query = _db.CertificationCampaignRuns.AsNoTracking()
            .Where(run => run.CertificationCampaignId == campaign.Id);
        if (startedAfter.HasValue)
        {
            query = query.Where(run => run.StartedAt >= startedAfter.Value);
        }

        var run = await query
            .OrderByDescending(item => item.StartedAt)
            .ThenByDescending(item => item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            return null;
        }

        return (await ProjectRunSummaryAsync(run, campaign.PublicId, campaign.Name, campaign.Code, cancellationToken))
            with { CampaignDeleted = campaign.IsDeleted };
    }

    public async Task ValidateExecutionAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        var campaign = await _db.CertificationCampaigns.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == campaignId, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró la campaña de certificación solicitada.");
        await ThrowIfCampaignDeletionPendingAsync(campaign.Id, cancellationToken);
        await ResolveCertifierSysUserIdAsync(campaign.OwnerPersonId, cancellationToken);
    }

    public async Task<CertificationExecutionQueuePlan> GetExecutionQueuePlanAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        var campaign = await _db.CertificationCampaigns.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == campaignId, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró la campaña de certificación solicitada.");
        if (campaign.Status == CertificationCampaignStatuses.Draft)
            throw new InvalidOperationException("El borrador debe activarse mediante el gobierno de Campañas antes de crear una ejecución.");
        await ThrowIfCampaignDeletionPendingAsync(campaign.Id, cancellationToken);
        await ResolveCertifierSysUserIdAsync(campaign.OwnerPersonId, cancellationToken);

        var executionScope = await ResolveExecutionScopeAsync(campaign.ScopeJson, cancellationToken);
        var connectors = await ResolveExecutionConnectorResourcesAsync(executionScope, cancellationToken);
        return new CertificationExecutionQueuePlan(campaign.Id, campaign.PublicId, connectors);
    }

    public async Task<CertificationExecutionQueuePlan> GetRetryFailedSourcesQueuePlanAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        var previousRun = await _db.CertificationCampaignRuns.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == runId, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró la ejecución de campaña solicitada.");
        await RequireUnchangedRetryPlatformsAsync(previousRun, cancellationToken);
        var failedConnectorIds = await ReadRetryableConnectorIdsAsync(previousRun, cancellationToken);
        if (failedConnectorIds.Count == 0)
        {
            throw new InvalidOperationException("La ejecución no tiene fuentes fallidas pendientes de reintento.");
        }

        var campaign = await _db.CertificationCampaigns.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == previousRun.CertificationCampaignId, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró la campaña asociada a la ejecución.");
        var connectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => failedConnectorIds.Contains(x.PublicId))
            .OrderBy(x => x.Code)
            .Select(x => new CertificationExecutionConnectorResource(x.Id, x.PublicId, x.Code, x.Name))
            .ToListAsync(cancellationToken);
        return new CertificationExecutionQueuePlan(campaign.Id, campaign.PublicId, connectors);
    }

    public async Task<CertificationCampaignRunResult> ExecuteAsync(
        Guid campaignId,
        string triggerSource,
        CancellationToken cancellationToken = default,
        Guid? executionQueueItemPublicId = null,
        Func<CertificationCampaignExecutionProgress, CancellationToken, Task>? progressCallback = null
    )
    {
        return await ExecuteCoreAsync(campaignId, triggerSource, null, null, null, null, cancellationToken,
            executionQueueItemPublicId, progressCallback);
    }

    public async Task<CertificationCampaignRunResult> ExecuteRecurringAsync(
        Guid campaignId,
        DateTimeOffset scheduledOccurrenceAt,
        int recurrenceRevision,
        string triggerSource,
        CancellationToken cancellationToken = default,
        Guid? executionQueueItemPublicId = null,
        Func<CertificationCampaignExecutionProgress, CancellationToken, Task>? progressCallback = null
    )
    {
        return await ExecuteCoreAsync(
            campaignId,
            triggerSource,
            scheduledOccurrenceAt,
            recurrenceRevision,
            null,
            null,
            cancellationToken,
            executionQueueItemPublicId,
            progressCallback);
    }

    public async Task<CertificationCampaignRunResult> RetryFailedSourcesAsync(
        Guid runId,
        string triggerSource,
        CancellationToken cancellationToken = default,
        Guid? executionQueueItemPublicId = null,
        Func<CertificationCampaignExecutionProgress, CancellationToken, Task>? progressCallback = null
    )
    {
        var previousRun = await _db.CertificationCampaignRuns.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == runId, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró la ejecución de campaña solicitada.");
        await RequireUnchangedRetryPlatformsAsync(previousRun, cancellationToken);
        var previousSources = Deserialize<List<CertificationEvidenceSourceResult>>(previousRun.EvidenceSourcesJson)
                              ?? new List<CertificationEvidenceSourceResult>();
        var failedConnectorIds = await ReadRetryableConnectorIdsAsync(previousRun, cancellationToken);
        if (failedConnectorIds.Count == 0)
        {
            throw new InvalidOperationException("La ejecución no tiene fuentes fallidas pendientes de reintento.");
        }

        var campaignId = await _db.CertificationCampaigns.AsNoTracking()
            .Where(x => x.Id == previousRun.CertificationCampaignId)
            .Select(x => x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
        if (campaignId == Guid.Empty)
        {
            throw new KeyNotFoundException("No se encontró la campaña asociada a la ejecución.");
        }

        var inheritedSources = previousSources
            .Where(CertificationEvidenceSourceEvaluator.IsAvailable)
            .Where(source => !failedConnectorIds.Contains(source.ConnectorId))
            .Select(source => source with { Inherited = true })
            .ToList();
        return await ExecuteCoreAsync(campaignId, triggerSource, null, null, previousRun.Id,
            new RetryEvidenceContext(failedConnectorIds, inheritedSources, previousRun.ScopeSnapshotJson),
            cancellationToken, executionQueueItemPublicId, progressCallback);
    }

    private async Task<CertificationCampaignRunResult> ExecuteCoreAsync(
        Guid campaignId,
        string triggerSource,
        DateTimeOffset? scheduledOccurrenceAt,
        int? recurrenceRevision,
        long? retryOfCertificationCampaignRunId,
        RetryEvidenceContext? retryEvidence,
        CancellationToken cancellationToken,
        Guid? executionQueueItemPublicId,
        Func<CertificationCampaignExecutionProgress, CancellationToken, Task>? progressCallback
    )
    {
        using var performance = new CertificationPerformanceSession(campaignId, executionQueueItemPublicId);
        performance.StartStage("etapa.preparacion");
        var lastReportedPercent = -1;
        var lastReportedMessage = string.Empty;
        long lastReportedCurrent = -1;
        long lastReportedTotal = -1;
        var resultCommitted = false;
        async Task ReportProgressAsync(
            int percent,
            long current,
            long total,
            string message,
            CancellationToken token)
        {
            if (progressCallback is null)
            {
                return;
            }

            // Sólo la finalización autoritativa del trabajo puede publicar 100%.
            var normalizedPercent = Math.Clamp(percent, 0, CertificationCampaignProgressPolicy.ViewPrepared);
            var normalizedMessage = message.Trim();
            var completedCount = total > 0 && current >= total
                && (current != lastReportedCurrent || total != lastReportedTotal);
            if (normalizedPercent < lastReportedPercent
                || (normalizedPercent == lastReportedPercent
                    && string.Equals(normalizedMessage, lastReportedMessage, StringComparison.Ordinal)
                    && !completedCount))
            {
                return;
            }

            lastReportedPercent = normalizedPercent;
            lastReportedMessage = normalizedMessage;
            lastReportedCurrent = current;
            lastReportedTotal = total;
            using var progressTiming = CertificationPerformanceSession.Measure("progreso.publicacion");
            await progressCallback(new CertificationCampaignExecutionProgress(
                normalizedPercent,
                Math.Max(0, current),
                Math.Max(0, total),
                normalizedMessage, IsResultCommitted: resultCommitted), token);
            progressTiming?.Complete();
        }

        async Task CheckpointAsync()
        {
            if (progressCallback is null) return;
            using var progressTiming = CertificationPerformanceSession.Measure("progreso.publicacion");
            await progressCallback(new CertificationCampaignExecutionProgress(
                Math.Max(0, lastReportedPercent), Math.Max(0, lastReportedCurrent), Math.Max(0, lastReportedTotal),
                lastReportedMessage, IsSafeCheckpoint: true), cancellationToken);
            progressTiming?.Complete();
        }

        await ReportProgressAsync(CertificationCampaignProgressPolicy.NotStarted, 0, 0,
            "Validando la campaña de certificación", cancellationToken);
        var campaign = await _db.CertificationCampaigns.FirstOrDefaultAsync(x => x.PublicId == campaignId, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró la campaña de certificación solicitada.");
        if (campaign.Status == CertificationCampaignStatuses.Draft)
            throw new InvalidOperationException("El borrador todavía no tiene una activación efectiva para ejecutar la certificación.");
        await ThrowIfCampaignDeletionPendingAsync(campaign.Id, cancellationToken);
        var resumedRun = executionQueueItemPublicId.HasValue
            ? await FindRunForQueueItemAsync(campaign.Id, executionQueueItemPublicId.Value, cancellationToken)
            : null;
        if (resumedRun?.Status is CertificationCampaignRunStatuses.PendingVerification or CertificationCampaignRunStatuses.Verified)
        {
            resultCommitted = true;
            await ReportProgressAsync(CertificationCampaignProgressPolicy.ViewPrepared, 5, 5,
                "La ejecución ya tiene un resultado confirmado", cancellationToken);
            return await BuildRunResultAsync(resumedRun, campaign, cancellationToken);
        }
        if (resumedRun?.Status is CertificationCampaignRunStatuses.Cancelled)
            throw new InvalidOperationException("La ejecución de este trabajo ya terminó y no puede reanudarse.");
        if (resumedRun?.Status is CertificationCampaignRunStatuses.Failed)
            resumedRun = null;

        if (scheduledOccurrenceAt.HasValue && resumedRun is null)
        {
            if (!recurrenceRevision.HasValue || recurrenceRevision <= 0)
            {
                throw new InvalidOperationException("La ocurrencia recurrente no contiene una revisión válida.");
            }
            if (campaign.RecurrenceRevision != recurrenceRevision.Value)
            {
                throw new InvalidOperationException("La ocurrencia pertenece a una configuración de recurrencia anterior y ya no puede ejecutarse.");
            }
            if (string.Equals(campaign.RecurrenceStatus, CertificationCampaignRecurrenceStatuses.Cancelled, StringComparison.OrdinalIgnoreCase)
                || string.Equals(campaign.RecurrenceStatus, CertificationCampaignRecurrenceStatuses.Paused, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("La recurrencia fue pausada o cancelada antes de iniciar esta ocurrencia.");
            }

            var existingRun = await _db.CertificationCampaignRuns.AsNoTracking()
                .FirstOrDefaultAsync(x => x.CertificationCampaignId == campaign.Id
                    && x.RecurrenceRevision == recurrenceRevision
                    && x.ScheduledOccurrenceAt == scheduledOccurrenceAt, cancellationToken);
            if (existingRun is not null)
            {
                if (existingRun.Status is CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused)
                {
                    throw new InvalidOperationException("La ocurrencia recurrente ya tiene una ejecución activa.");
                }
                return await BuildRunResultAsync(existingRun, campaign, cancellationToken);
            }
        }
        var certifierSysUserId = await ResolveCertifierSysUserIdAsync(resumedRun?.OwnerPersonIdSnapshot ?? campaign.OwnerPersonId, cancellationToken);

        var resumedRunId = resumedRun?.Id ?? 0;
        var hasActiveRun = await _db.CertificationCampaignRuns.AsNoTracking()
            .AnyAsync(x => x.CertificationCampaignId == campaign.Id && x.Id != resumedRunId
                && (x.Status == CertificationCampaignRunStatuses.Running || x.Status == CertificationCampaignRunStatuses.Paused), cancellationToken);
        if (hasActiveRun)
        {
            throw new InvalidOperationException("La campaña ya tiene una ejecución activa. Espere su finalización antes de volver a ejecutarla.");
        }

        var recurrenceTimeZone = scheduledOccurrenceAt.HasValue
            ? await _systemTimeZone.GetAsync(cancellationToken)
            : null;
        var systemTimeZoneIdSnapshot = recurrenceTimeZone?.Id ?? string.Empty;

        var manualAdditional = resumedRun?.TriggerSource == CertificationExecutionSources.ManualAdditional
            || triggerSource == CertificationExecutionSources.ManualAdditional
            || retryOfCertificationCampaignRunId.HasValue && await _db.CertificationCampaignRuns.AsNoTracking().AnyAsync(
                x => x.Id == retryOfCertificationCampaignRunId.Value && x.TriggerSource == CertificationExecutionSources.ManualAdditional, cancellationToken);
        var run = resumedRun ?? new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id,
            ScheduledOccurrenceAt = scheduledOccurrenceAt,
            RecurrenceRevision = recurrenceRevision,
            CompanyIdSnapshot = campaign.CompanyId,
            OwnerPersonIdSnapshot = campaign.OwnerPersonId,
            RecurrenceCronExpressionSnapshot = scheduledOccurrenceAt.HasValue ? campaign.Schedule : string.Empty,
            SystemTimeZoneIdSnapshot = systemTimeZoneIdSnapshot,
            RunNumber = ExecutionIdentifierGenerator.CreateCertificationRunNumber(),
            Status = CertificationCampaignRunStatuses.Running,
            TriggerSource = manualAdditional ? CertificationExecutionSources.ManualAdditional : NormalizeSource(triggerSource),
            EvaluationVersion = campaign.EvaluationVersion,
            ScopeSnapshotJson = retryEvidence?.ScopeSnapshotJson
                                ?? (string.IsNullOrWhiteSpace(campaign.ScopeJson) ? "{}" : campaign.ScopeJson),
            RetryOfCertificationCampaignRunId = retryOfCertificationCampaignRunId,
            StartedAt = DateTimeOffset.UtcNow
        };
        var performanceOutcome = "Fallida";
        try
        {
            if (resumedRun is null) _db.CertificationCampaignRuns.Add(run);
            run.Status = CertificationCampaignRunStatuses.Running;
            run.ErrorMessage = string.Empty;
            if (!manualAdditional)
            {
                campaign.Status = CertificationCampaignStatuses.Running;
                campaign.StartDate ??= run.StartedAt;
            }
            campaign.LastExecutedAt = run.StartedAt;
            campaign.LastExecutionStatus = CertificationCampaignRunStatuses.Running;
            _db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
            {
                CertificationCampaignId = campaign.Id,
                CertificationCampaignRun = run,
                Stage = resumedRun is null ? "EvaluationStarted" : "EvaluationResumed",
                Level = "Information",
                Message = resumedRun is null ? $"Inició la evaluación transparente {run.EvaluationVersion}." : "Se reanudó la misma ejecución de certificación.",
                DetailsJson = JsonSerializer.Serialize(new { run.RunNumber, run.TriggerSource, run.ScheduledOccurrenceAt, run.RecurrenceRevision, executionQueueItemPublicId })
            });
            if (resumedRun is null)
                await RegisteredRunNotice.StartCertificationAsync(_db, run, campaign.Name, executionQueueItemPublicId.HasValue, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
            await ReportProgressAsync(CertificationCampaignProgressPolicy.NotStarted, 0, 0,
                "Evaluación iniciada", cancellationToken);

            await CheckpointAsync();
            if (retryOfCertificationCampaignRunId.HasValue)
            {
                // Ya existe el Run activo: la edición administrativa no puede mover
                // su contexto entre esta comprobación y la captura de evidencia.
                var previousRun = await _db.CertificationCampaignRuns.AsNoTracking().SingleAsync(
                    x => x.Id == retryOfCertificationCampaignRunId.Value, cancellationToken);
                await RequireUnchangedRetryPlatformsAsync(previousRun, cancellationToken);
            }
            await ReportProgressAsync(CertificationCampaignProgressPolicy.NotStarted, 0, 0,
                "Resolviendo el alcance de la campaña", cancellationToken);
            var preparationCompleted = resumedRun is not null && await _db.CertificationCampaignEvents.AsNoTracking()
                .AnyAsync(x => x.CertificationCampaignRunId == run.Id && x.Stage == "ScopeResolved", cancellationToken);
            var executionScope = await ResolveExecutionScopeAsync(run.ScopeSnapshotJson, cancellationToken,
                persistedSnapshot: preparationCompleted || retryOfCertificationCampaignRunId.HasValue);
            executionScope = preparationCompleted ? executionScope : await FreezeExecutionScopeAsync(
                executionScope,
                run.CompanyIdSnapshot,
                run.StartedAt,
                cancellationToken);
            var scopedPeople = TryReadPersonContexts(executionScope.SnapshotJson, out var preparedPeople)
                ? preparedPeople.Count : executionScope.EvaluationScope.PersonIds.Count;
            await ReportProgressAsync(CertificationCampaignProgressPolicy.ScopeDefinitionResolved, scopedPeople, scopedPeople,
                "Definición del alcance resuelta", cancellationToken);
            await ReportProgressAsync(CertificationCampaignProgressPolicy.ScopeFrozen, 0, 0,
                $"Alcance preparado: {PeopleLabel(scopedPeople)}. Preparando fuentes de evidencia", cancellationToken);
            if (!preparationCompleted)
            {
            performance.StartStage("etapa.descubrimiento");
            executionScope = await PrepareAccountDiscoveryAsync(run, executionScope, retryOfCertificationCampaignRunId,
                cancellationToken, ReportProgressAsync);
            executionScope = await FreezeConnectorPlatformContextsAsync(executionScope, cancellationToken);
            // El descubrimiento puede reintentar una transacción por interbloqueo y limpiar
            // el seguimiento del contexto compartido. Recuperar las filas existentes evita
            // agregar de nuevo el grafo de la campaña al registrar el siguiente evento.
            campaign = await _db.CertificationCampaigns.SingleAsync(x => x.Id == campaign.Id, cancellationToken);
            run = await _db.CertificationCampaignRuns.SingleAsync(x => x.Id == run.Id, cancellationToken);
            run.ScopeSnapshotJson = executionScope.SnapshotJson;
            _db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
            {
                CertificationCampaignId = campaign.Id,
                CertificationCampaignRunId = run.Id,
                Stage = "ScopeResolved",
                Level = "Information",
                Message = $"Alcance congelado para la ejecución: {PeopleLabel(executionScope.EvaluationScope.PersonIds.Count)}.",
                DetailsJson = CertificationScopeSnapshotProjector.ToPublicJson(executionScope.SnapshotJson)
            });
            await _db.SaveChangesAsync(cancellationToken);
            }
            await ReportProgressAsync(CertificationCampaignProgressPolicy.AccountDiscoveryCompleted, 0, 0,
                "Descubrimiento de Cuentas finalizado; preparando captura", cancellationToken);
            await CheckpointAsync();

            performance.StartStage("etapa.captura");
            var savedEvidenceJson = resumedRun is null ? null : await _db.CertificationCampaignEvents.AsNoTracking()
                .Where(x => x.CertificationCampaignRunId == run.Id && x.Stage == "EvidenceCaptured")
                .OrderByDescending(x => x.Id).Select(x => x.DetailsJson).FirstOrDefaultAsync(cancellationToken);
            CertificationEvidencePreparationResult evidence;
            if (savedEvidenceJson is not null)
            {
                evidence = Deserialize<CertificationEvidencePreparationResult>(savedEvidenceJson)
                    ?? throw new InvalidOperationException("No se pudo recuperar la evidencia guardada de esta ejecución.");
            }
            else
            {
                CertificationEvidencePreparationResult capturedEvidence;
                await ReportProgressAsync(CertificationCampaignProgressPolicy.AccountDiscoveryCompleted, 0, 0,
                    "Capturando evidencia desde los conectores", cancellationToken);
                Task CaptureProgressAsync(int processed, int total, CancellationToken token)
                    => ReportProgressAsync(CertificationCampaignProgressPolicy.CalculateCaptureProgress(processed, total),
                        processed, total, "Capturando evidencia por fuente", token);
                if (retryEvidence is null
                    && executionScope.ResolvedFromDimensions
                    && executionScope.EvidenceScope.TechnicalPlatformIds.Count == 0
                    && executionScope.EvidenceScope.BusinessApplicationIds.Count == 0)
                {
                    capturedEvidence = new CertificationEvidencePreparationResult(
                        true,
                        DateTimeOffset.UtcNow,
                        Array.Empty<CertificationEvidenceSourceResult>(),
                        Array.Empty<string>(),
                        new[] { "El alcance resuelto no contiene accesos que requieran captura de conectores." });
                }
                else
                {
                    if (retryEvidence is not null)
                    {
                        capturedEvidence = await _connectorCapture.PrepareCertificationEvidenceAsync(
                            executionScope.EvidenceScope,
                            retryEvidence.ConnectorIds,
                            cancellationToken,
                            executionScope.PopulationResolved, CaptureProgressAsync);
                    }
                    else if (executionScope.EvidenceConnectorIds is not null)
                    {
                        capturedEvidence = await _connectorCapture.PrepareCertificationEvidenceAsync(
                            executionScope.EvidenceScope,
                            executionScope.EvidenceConnectorIds,
                            cancellationToken,
                            executionScope.PopulationResolved, CaptureProgressAsync);
                    }
                    else
                    {
                        capturedEvidence = await _connectorCapture.PrepareCertificationEvidenceAsync(
                            executionScope.EvidenceScope,
                            cancellationToken,
                            executionScope.PopulationResolved, CaptureProgressAsync);
                    }
                }
                evidence = retryEvidence is null
                    ? capturedEvidence
                    : MergeRetriedEvidence(capturedEvidence, retryEvidence.InheritedSources);
                var availableEvidenceSourceCount = evidence.Sources.Count(
                    CertificationEvidenceSourceEvaluator.IsAvailable);
                var unavailableEvidenceSourceCount = evidence.Sources.Count(
                    CertificationEvidenceSourceEvaluator.RequiresRetry);
                run.AvailableEvidenceSourceCount = availableEvidenceSourceCount;
                run.UnavailableEvidenceSourceCount = unavailableEvidenceSourceCount;
                run.EvidenceStatus = ResolveEvidenceStatus(availableEvidenceSourceCount, unavailableEvidenceSourceCount, evidence.Succeeded);
                run.EvidenceSourcesJson = JsonSerializer.Serialize(evidence.Sources);
                _db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
                {
                    CertificationCampaignId = campaign.Id,
                    CertificationCampaignRun = run,
                    Stage = "EvidenceCaptured",
                    Level = run.EvidenceStatus == CertificationEvidenceStatuses.Complete ? "Information" : "Warning",
                    Message = run.EvidenceStatus switch
                    {
                        CertificationEvidenceStatuses.Complete => $"Evidencia capturada desde {SourcesLabel(availableEvidenceSourceCount)}: {evidence.RecordsRead} registros leídos y {evidence.RecordsNormalized} normalizados.",
                        CertificationEvidenceStatuses.Partial => $"Evidencia parcial: {SourcesLabel(availableEvidenceSourceCount)} {(availableEvidenceSourceCount == 1 ? "disponible" : "disponibles")} y {unavailableEvidenceSourceCount} con incidencias.",
                        _ => $"No hubo evidencia disponible: {SourcesLabel(unavailableEvidenceSourceCount)} con incidencias."
                    },
                    DetailsJson = JsonSerializer.Serialize(evidence)
                });
                await _db.SaveChangesAsync(cancellationToken);
            }
            await ReportProgressAsync(CertificationCampaignProgressPolicy.EvidenceCaptured, 0, 0,
                "Evidencia capturada; preparando la lista de accesos", cancellationToken);
            await CheckpointAsync();

            performance.StartStage("etapa.hechos");
            // La proyección observada se aplica en contextos cortos por Cuenta.
            // Descartar las instancias anteriores antes de construir los hechos.
            _db.ChangeTracker.Clear();
            var facts = executionScope.PopulationResolved && executionScope.EvaluationScope.PersonIds.Count == 0
                && executionScope.EvaluationScope.AccountIds.Count == 0
                ? Array.Empty<CertificationAccessFact>()
                : await BuildFactsAsync(executionScope.EvaluationScope, evidence, cancellationToken,
                    async (processed, total, token) =>
                    {
                        var percent = CertificationCampaignProgressPolicy.CalculateAccessProgress(processed, total);
                        await ReportProgressAsync(percent, processed, total,
                            "Calculando accesos esperados por identidad", token);
                    });
            await ReportProgressAsync(CertificationCampaignProgressPolicy.EvaluationCompleted, facts.Count, facts.Count,
                $"Modelo de acceso calculado: {facts.Count} ítems", cancellationToken);
            await CheckpointAsync();
            performance.StartStage("etapa.evaluacionypersistencia");
            var now = DateTimeOffset.UtcNow;
            // La captura puede durar mientras se pausa la recurrencia. La finalización
            // debe cargar la versión vigente de la Campaña antes de escribirla.
            _db.ChangeTracker.Clear();
            var persisted = await PersistDiscoveryAwareEvaluationAsync(campaign.Id, run.Id, facts, executionScope,
                evidence, certifierSysUserId, now, ReportProgressAsync, cancellationToken);
            resultCommitted = true;
            campaign = persisted.Campaign;
            run = persisted.Run;
            var evaluations = persisted.Evaluations;
            var items = persisted.Result.Items;
            var accessDeviations = persisted.Result.AccessDeviations;
            var certificationEvidencePackage = persisted.Package;
            await ReportProgressAsync(CertificationCampaignProgressPolicy.ResultCommitted, 3,
                CertificationCampaignProgressPolicy.FinalizationSteps,
                "Resultados y evidencia guardados", cancellationToken);

            performance.StartStage("etapa.auditoria");
            await _audit.WriteAsync(
                "CertificationCampaignExecuted",
                nameof(CertificationCampaign),
                campaign.PublicId,
                newValues: new { run.PublicId, run.RunNumber, run.TotalItems, run.EvaluatedCount, run.NotEvaluableCount, run.EvidenceStatus, run.CompliantCount, findings = accessDeviations.Count, campaign.OwnerPersonId, CertifierSysUserId = certifierSysUserId },
                justification: "Ejecución de campaña con comparación de política esperada y evidencia de plataforma.",
                cancellationToken: cancellationToken);
            await ReportProgressAsync(CertificationCampaignProgressPolicy.ResultAudited, 4,
                CertificationCampaignProgressPolicy.FinalizationSteps,
                "Resultado auditado; preparando la vista final", cancellationToken);

            performance.StartStage("etapa.vistafinal");
            var completed = await BuildRunResultAsync(run, campaign, cancellationToken);
            await ReportProgressAsync(CertificationCampaignProgressPolicy.ViewPrepared, 5,
                CertificationCampaignProgressPolicy.FinalizationSteps,
                "Resultado preparado; cerrando el trabajo", cancellationToken);
            performanceOutcome = "Completada";
            return completed with
            {
                Events = completed.Events.Concat(new[]
                {
                    "Política esperada calculada desde posiciones laborales, Roles Técnicos y asignaciones directas aprobadas.",
                    $"Evidencia de fuentes: {run.AvailableEvidenceSourceCount} disponibles y {run.UnavailableEvidenceSourceCount} con incidencias.",
                    $"Se generaron {evaluations.Count} ítems: {run.EvaluatedCount} evaluados, {run.NotEvaluableCount} no evaluables y {accessDeviations.Count} desvíos. La remediación manual y automática está desactivada en esta fase; no se crearon tareas.",
                    $"Paquete de evidencias de certificación {certificationEvidencePackage.PackageNumber} sellado con SHA-256 {certificationEvidencePackage.IntegrityHash}."
                }).Distinct(StringComparer.Ordinal).ToArray()
            };
        }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            var savedRun = run.Id > 0
                ? await _db.CertificationCampaignRuns.FirstOrDefaultAsync(x => x.Id == run.Id, CancellationToken.None)
                : executionQueueItemPublicId.HasValue
                    ? await FindRunForQueueItemAsync(campaign.Id, executionQueueItemPublicId.Value, CancellationToken.None) : null;
            if ((savedRun?.Status is CertificationCampaignRunStatuses.PendingVerification or CertificationCampaignRunStatuses.Verified)
                && ex is OperationCanceledException or CertificationExecutionControlRequestedException)
            {
                resultCommitted = true;
                performanceOutcome = "Completada";
                if (progressCallback is not null)
                {
                    try { await progressCallback(new(CertificationCampaignProgressPolicy.ViewPrepared, 5, 5,
                        "Resultado confirmado; cerrando el trabajo", IsResultCommitted: true), CancellationToken.None); }
                    catch { /* El resultado confirmado conserva autoridad aunque falle la publicación de progreso. */ }
                }
                var savedCampaign = await _db.CertificationCampaigns.SingleAsync(x => x.Id == campaign.Id, CancellationToken.None);
                return await BuildRunResultAsync(savedRun, savedCampaign, CancellationToken.None);
            }

            var control = ex as CertificationExecutionControlRequestedException;
            var cancelled = control?.Cancelled == true || (ex is OperationCanceledException
                && (!executionQueueItemPublicId.HasValue
                    || await _db.ExecutionQueueItems.AsNoTracking().AnyAsync(x => x.PublicId == executionQueueItemPublicId.Value
                        && x.CancelRequested, CancellationToken.None)));
            if (ex is OperationCanceledException && !cancelled)
            {
                // La detención del Worker permite continuar el mismo trabajo desde sus fases persistidas.
                performanceOutcome = "Interrumpida";
                throw;
            }
            var outcomeStatus = cancelled ? CertificationCampaignRunStatuses.Cancelled
                : control is not null ? CertificationCampaignRunStatuses.Paused : CertificationCampaignRunStatuses.Failed;
            performanceOutcome = cancelled ? "Cancelada" : control is not null ? "Pausada" : "Fallida";
            var safeError = cancelled ? "Se canceló la ejecución de certificación."
                : control is not null ? "La ejecución quedó pausada en un punto seguro."
                : ExecutionFailureClassifier.SanitizeMessage(ex.Message);
            await PersistExecutionInterruptionAsync(savedRun?.Id ?? run.Id, campaign.Id, safeError, ex.GetType().Name, outcomeStatus);
            throw;
        }
        finally
        {
            var report = performance.Finish(run.PublicId, performanceOutcome);
            await CertificationPerformanceWriter.TryWriteAsync(_db, campaign.Id, run.Id, report, _performanceLogger);
        }
    }

    private Task<CertificationCampaignRun?> FindRunForQueueItemAsync(long campaignId, Guid queueItemId, CancellationToken cancellationToken)
    {
        var marker = $"\"executionQueueItemPublicId\":\"{queueItemId:D}\"";
        return (from run in _db.CertificationCampaignRuns
                join entry in _db.CertificationCampaignEvents on run.Id equals entry.CertificationCampaignRunId
                where run.CertificationCampaignId == campaignId && entry.Stage == "EvaluationStarted" && entry.DetailsJson.Contains(marker)
                select run).OrderByDescending(run => run.Id).FirstOrDefaultAsync(cancellationToken);
    }

    private async Task PersistExecutionInterruptionAsync(
        long runId,
        long campaignId,
        string safeError,
        string errorType,
        string outcomeStatus
    )
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            _db.ChangeTracker.Clear();
            try
            {
                var failedRun = await _db.CertificationCampaignRuns
                    .FirstOrDefaultAsync(x => x.Id == runId, CancellationToken.None);
                var failedCampaign = await _db.CertificationCampaigns
                    .FirstOrDefaultAsync(x => x.Id == campaignId, CancellationToken.None);
                if (failedRun is null || failedCampaign is null)
                {
                    return;
                }

                if (failedRun.Status is not (CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused))
                {
                    // Otra transacción ya publicó un resultado terminal. Nunca sustituir
                    // una verificación humana por un fallo tardío del ejecutor.
                    return;
                }

                var paused = outcomeStatus == CertificationCampaignRunStatuses.Paused;
                var failed = outcomeStatus == CertificationCampaignRunStatuses.Failed;
                CertificationRunInterruptionState.Apply(failedRun, failedCampaign, outcomeStatus, safeError, DateTimeOffset.UtcNow);
                if (!paused) await MarkInterruptedAccountDiscoveriesAsync(runId, safeError, failedRun.FinishedAt!.Value);

                var stage = paused ? "EvaluationPaused" : failed ? "EvaluationFailed" : "EvaluationCancelled";
                var failureEventExists = await _db.CertificationCampaignEvents.AsNoTracking()
                    .AnyAsync(x => x.CertificationCampaignRunId == failedRun.Id && x.Stage == stage, CancellationToken.None);
                if (paused || !failureEventExists)
                {
                    _db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
                    {
                        CertificationCampaignId = failedCampaign.Id,
                        CertificationCampaignRunId = failedRun.Id,
                        Stage = stage,
                        Level = failed ? "Error" : "Information",
                        Message = safeError,
                        DetailsJson = JsonSerializer.Serialize(new { error = safeError, errorType })
                    });
                }

                await _db.SaveChangesAsync(CancellationToken.None);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
            }
        }
    }

    public async Task<CertificationCampaignRunResult?> GetRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        using var readBudget=ReportReadBudget.Current is null?ReportReadBudget.Begin():null;
        var accessibleRun = await FindAccessibleRunAsync(runId, cancellationToken);
        if (accessibleRun is null) return null;
        var result = await BuildRunResultAsync(accessibleRun.Value.Run, accessibleRun.Value.Campaign, cancellationToken);
        var pending = await EntityPendingOperationSummaryQuery.ForEntityAsync(_db, nameof(CertificationCampaignRun),
            accessibleRun.Value.Run.Id, runId, [], cancellationToken);
        return result with { Run = result.Run with { PendingOperations = pending } };
    }

    public async Task<CertificationCampaignRunLiveResult?> GetRunLiveAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        using var readBudget=ReportReadBudget.Current is null?ReportReadBudget.Begin():null;
        var accessibleRun = await FindAccessibleRunAsync(runId, cancellationToken);
        if (accessibleRun is null)
        {
            return null;
        }

        var (run, campaign) = accessibleRun.Value;
        var eventRows = await _db.CertificationCampaignEvents.AsNoTracking()
            .Where(item => item.CertificationCampaignRunId == run.Id)
            .OrderBy(item => item.OccurredAt)
            .ThenBy(item => item.Id)
            .Select(item => new { item.OccurredAt, item.Stage, item.Message })
            .ToListAsync(cancellationToken);
        var events = eventRows
            .Select(item => new CertificationRunEventView(
                item.OccurredAt,
                item.Stage,
                CertificationRunEventView.ResolveTitle(item.Stage),
                item.Message))
            .ToList();
        var (queueItemId, progress) = await ReadRunLiveProgressAsync(run, cancellationToken);

        return new CertificationCampaignRunLiveResult(
            (await ProjectRunSummaryAsync(run, campaign.PublicId, campaign.Name, campaign.Code, cancellationToken)) with
            {
                CampaignDeleted = campaign.IsDeleted,
                ExecutionQueueItemId = queueItemId,
                PendingOperations = await EntityPendingOperationSummaryQuery.ForEntityAsync(_db, nameof(CertificationCampaignRun), run.Id, run.PublicId, [], cancellationToken)
            },
            events.Select(item => item.Message).ToArray(),
            Deserialize<object>(CertificationScopeSnapshotProjector.ToPublicJson(run.ScopeSnapshotJson)),
            events,
            progress);
    }

    public Task<CertificationHierarchyNodePage?> GetHierarchyAsync(
        Guid runId,
        CertificationHierarchyQuery query,
        CancellationToken cancellationToken = default
    )
        => GetHierarchySqlAsync(runId, query, cancellationToken);

    public Task<CertificationHierarchyPersonSearchPage?> SearchHierarchyPersonRoutesAsync(
        Guid runId,
        string query,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default
    )
        => SearchHierarchyRoutesSqlAsync(runId,query,page,pageSize,cancellationToken);

    public async Task<CertificationHierarchyPersonAccessDetail?> GetHierarchyPersonAccessDetailAsync(
        Guid runId,
        string nodeKey,
        Guid personPublicId,
        CancellationToken cancellationToken = default
    )
    {
        using var readBudget=ReportReadBudget.Current is null?ReportReadBudget.Begin():null;
        var accessibleRun = await FindAccessibleRunAsync(runId, cancellationToken);
        if (accessibleRun is null)
        {
            return null;
        }
        var detail = await BuildRunResultAsync(
            accessibleRun.Value.Run,
            accessibleRun.Value.Campaign,
            cancellationToken);
        EnsureCompleteHierarchyCapacity(detail.Evaluations,detail.PersonResults??[],
            CertificationHierarchySnapshotReader.ReadTechnicalApplications(accessibleRun.Value.Run.ScopeSnapshotJson),"consulta completa heredada");
        var result = CertificationHierarchyProjection.BuildPersonAccessDetail(
            runId,
            nodeKey,
            personPublicId,
            detail.Evaluations,
            detail.PersonResults ?? Array.Empty<CertificationPersonResult>(),
            CertificationHierarchySnapshotReader.ReadTechnicalApplications(
                accessibleRun.Value.Run.ScopeSnapshotJson),
            detail.EvidenceSources ?? Array.Empty<CertificationEvidenceSourceView>(),
            detail.AccessDeviations);
        return result is null
            ? null
            : result with { MaxEvidenceAttachmentBytes = _maxCertificationAnnotationFileBytes };
    }

    public async Task<IReadOnlyList<CertificationItemAnnotationView>?> GetItemAnnotationsAsync(
        Guid runId,
        Guid itemId,
        CancellationToken cancellationToken = default
    )
    {
        var item = await FindAccessibleItemAsync(runId, itemId, cancellationToken);
        if (item is null)
        {
            return null;
        }
        var annotations = await _db.CertificationItemAnnotations.AsNoTracking()
            .Where(x => x.CertificationItemId == item.Id)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
        var authorIds = annotations
            .Where(x => x.CreatedBySysUserId.HasValue)
            .Select(x => x.CreatedBySysUserId!.Value)
            .Distinct()
            .ToArray();
        var authors = authorIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.SysUsers.AsNoTracking()
                .Where(x => authorIds.Contains(x.Id))
                .ToDictionaryAsync(
                    x => x.Id,
                    x => string.IsNullOrWhiteSpace(x.DisplayName) ? x.Username : x.DisplayName,
                    cancellationToken);
        return annotations
            .Select(annotation => CertificationItemAnnotationProjector.Project(
                annotation,
                annotation.CreatedBySysUserId.HasValue
                    ? authors.GetValueOrDefault(annotation.CreatedBySysUserId.Value, "Usuario no identificado")
                    : "Usuario no identificado"))
            .ToList();
    }

    public async Task<CertificationItemAnnotationView?> AddItemAnnotationAsync(
        Guid runId,
        Guid itemId,
        CertificationItemAnnotationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var item = await FindAccessibleItemAsync(runId, itemId, cancellationToken);
        if (item is null)
        {
            return null;
        }
        var actor = await RequireAnnotationAuthorAsync(item, cancellationToken);
        var normalized = CertificationItemAnnotationPolicy.Normalize(
            request,
            _maxCertificationAnnotationFileBytes
        );
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var annotationNumber = (await _db.CertificationItemAnnotations
                .Where(x => x.CertificationItemId == item.Id)
                .Select(x => (int?)x.AnnotationNumber)
                .MaxAsync(ct) ?? 0) + 1;
            var annotation = new CertificationItemAnnotation
            {
                CertificationItemId = item.Id,
                AnnotationNumber = annotationNumber,
                Comment = normalized.Comment,
                FileName = normalized.FileName,
                ContentType = normalized.ContentType,
                FileSize = normalized.FileContent.LongLength,
                ContentHash = Sha256Hasher.ComputeLowerHex(normalized.FileContent),
                FileContent = normalized.FileContent,
                CreatedBySysUserId = actor.Id
            };
            _db.CertificationItemAnnotations.Add(annotation);
            await _db.SaveChangesAsync(ct);
            var view = CertificationItemAnnotationProjector.Project(
                annotation,
                string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.Username : actor.DisplayName);
            await _audit.WriteAsync(
                "CertificationItemAnnotationCreated",
                nameof(CertificationItemAnnotation),
                item.PublicId,
                newValues: view,
                cancellationToken: ct);
            await RegisteredRunNotice.AnnotationAsync(_db, item, annotation, ct);
            return view;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<CertificationItemAttachmentContent?> GetItemAnnotationAttachmentAsync(
        Guid runId,
        Guid itemId,
        int annotationNumber,
        CancellationToken cancellationToken = default
    )
    {
        var item = await FindAccessibleItemAsync(runId, itemId, cancellationToken);
        if (item is null)
        {
            return null;
        }
        var annotation = await _db.CertificationItemAnnotations.AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.AnnotationNumber == annotationNumber
                     && x.CertificationItemId == item.Id
                     && x.FileSize > 0,
                cancellationToken);
        if (annotation is null)
        {
            return null;
        }
        return new CertificationItemAttachmentContent(
            annotation.AnnotationNumber,
            annotation.FileName,
            annotation.ContentType,
            annotation.FileSize,
            annotation.ContentHash,
            annotation.FileContent);
    }

    public async Task<CertificationPersonResultPage?> GetPersonResultsAsync(
        Guid runId,
        CertificationPersonResultQuery query,
        CancellationToken cancellationToken = default
    )
    {
        if (_db.Database.IsSqlServer())
            return await GetPersonResultsSqlAsync(runId, query, cancellationToken);
        var accessibleRun = await FindAccessibleRunAsync(runId, cancellationToken);
        if (accessibleRun is null)
        {
            return null;
        }

        var results = await BuildPersonResultsAsync(
            accessibleRun.Value.Run,
            accessibleRun.Value.Campaign.CompanyId,
            cancellationToken);
        var search = query.Search?.Trim() ?? string.Empty;
        var searched = string.IsNullOrWhiteSpace(search)
            ? results
            : results.Where(result => PersonResultContains(result, search)).ToList();
        var counts = new CertificationPersonResultCounts(
            searched.Count,
            searched.Count(x => x.Metrics.Status == CertificationPersonResultStatuses.CertifiedWithoutFindings),
            searched.Count(x => x.Metrics.Status == CertificationPersonResultStatuses.WithFindings),
            searched.Count(x => x.Metrics.Status == CertificationPersonResultStatuses.CoverageIncomplete),
            searched.Count(x => x.Metrics.Status == CertificationPersonResultStatuses.NoApplicableAccess));
        var requestedStatus = query.Status?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(requestedStatus)
            ? searched
            : searched.Where(x => x.Metrics.Status.Equals(requestedStatus, StringComparison.OrdinalIgnoreCase)).ToList();
        if (query.ExcludeIncomplete)
            filtered = filtered.Where(x => x.Metrics.Status != CertificationPersonResultStatuses.CoverageIncomplete).ToList();
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        var ordered = CertificationPersonResultOrdering.Order(filtered, query.SortBy, query.SortDir);
        var totalPages = Math.Max(1, (int)Math.Ceiling(ordered.Count / (double)pageSize));
        var page = Math.Min(Math.Max(1, query.Page), totalPages);

        return new CertificationPersonResultPage(
            runId,
            page,
            pageSize,
            ordered.Count,
            counts,
            ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            query.ExcludeIncomplete ? filtered.Select(x => x.Metrics.TotalDeviationCount).DefaultIfEmpty(0).Max() : 0);
    }

    public async Task<CertificationPersonAccessDetail?> GetPersonAccessDetailAsync(
        Guid runId,
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        using var readBudget=ReportReadBudget.Current is null?ReportReadBudget.Begin():null;
        var accessibleRun = await FindAccessibleRunAsync(runId, cancellationToken);
        if (accessibleRun is null)
        {
            return null;
        }
        var personResults = _db.Database.IsSqlServer()
            ? await BuildPersonResultsSqlAsync(new(accessibleRun.Value.Run.Id,
                accessibleRun.Value.Campaign.CompanyId,accessibleRun.Value.Run.StartedAt),personId,cancellationToken)
            : await BuildPersonResultsAsync(accessibleRun.Value.Run,accessibleRun.Value.Campaign.CompanyId,cancellationToken);
        var personResult = personResults.FirstOrDefault(x => x.Person.PersonPublicId == personId);
        if (personResult is null)
        {
            return null;
        }
        var internalPersonId = personResult.Person.PersonId;

        var items = await _db.CertificationItems.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == accessibleRun.Value.Run.Id
                        && x.PersonId == internalPersonId)
            .OrderBy(x => x.SequenceNumber)
            .ToListAsync(cancellationToken);
        var accountIds = items.Where(x => x.AccountId.HasValue).Select(x => x.AccountId!.Value).Distinct().ToArray();
        var platformIds = items.Where(x => x.TechnicalPlatformId.HasValue).Select(x => x.TechnicalPlatformId!.Value).Distinct().ToArray();
        var applicationIds = items.Where(x => x.BusinessApplicationId.HasValue).Select(x => x.BusinessApplicationId!.Value).Distinct().ToArray();
        var accounts = accountIds.Length == 0
            ? new Dictionary<long, Account>()
            : await _db.Accounts.AsNoTracking().Where(x => accountIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var platforms = platformIds.Length == 0
            ? new Dictionary<long, TechnicalPlatform>()
            : await _db.TechnicalPlatforms.AsNoTracking().Where(x => platformIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var applications = applicationIds.Length == 0
            ? new Dictionary<long, BusinessApplication>()
            : await _db.BusinessApplications.AsNoTracking().Where(x => applicationIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var coverageConnectorIds = items
            .Where(x => string.IsNullOrWhiteSpace(
                CertificationAccessEvaluationEvidenceReader.ReadConnectorName(x.AccessEvaluationEvidenceJson)))
            .Select(CoverageConnectorId)
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToArray();
        var coverageConnectorNames = coverageConnectorIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _db.Connectors.IgnoreQueryFilters().AsNoTracking()
                .Where(x => coverageConnectorIds.Contains(x.PublicId))
                .ToDictionaryAsync(x => x.PublicId, x => x.Name, cancellationToken);
        var primaryFormal = personResult.Person.FormalAssignments.FirstOrDefault(x => x.IsPrimary)
            ?? personResult.Person.FormalAssignments.FirstOrDefault();
        var organizationUnitName = primaryFormal?.OrganizationPath.LastOrDefault()?.Name ?? string.Empty;
        var technicalScopeApplications = CertificationHierarchySnapshotReader.ReadTechnicalApplications(
            accessibleRun.Value.Run.ScopeSnapshotJson);
        var frozenEvidenceSources = Deserialize<List<CertificationEvidenceSourceResult>>(accessibleRun.Value.Run.EvidenceSourcesJson) ?? [];
        var accesses = items.Select(item =>
        {
            var discoveryPlatform = CertificationDiscoveryPlatformResolver.Resolve(item, technicalScopeApplications);
            var projected = CertificationEvaluationProjector.Project(item, frozenEvidenceSources);
            var coverageConnectorId = CoverageConnectorId(item);
            return projected with
            {
                PersonName = personResult.Person.PersonName,
                EmployeeNumber = personResult.Person.EmployeeNumber,
                AccountName = item.AccountId.HasValue ? accounts.GetValueOrDefault(item.AccountId.Value)?.Username ?? string.Empty
                    : item.AccessKind == CertificationAccessKinds.PlatformAccount ? item.AccessDisplayName : string.Empty,
                TechnicalPlatformId = discoveryPlatform?.TechnicalPlatformId ?? item.TechnicalPlatformId,
                TechnicalPlatformName = discoveryPlatform?.TechnicalPlatformName
                    ?? (item.TechnicalPlatformId.HasValue ? platforms.GetValueOrDefault(item.TechnicalPlatformId.Value)?.Name ?? string.Empty : string.Empty),
                ApplicationName = item.BusinessApplicationId.HasValue ? applications.GetValueOrDefault(item.BusinessApplicationId.Value)?.Name ?? string.Empty : string.Empty,
                OrganizationUnitName = organizationUnitName,
                ConnectorName = !string.IsNullOrWhiteSpace(projected.ConnectorName)
                    ? projected.ConnectorName
                    : coverageConnectorNames.GetValueOrDefault(coverageConnectorId, string.Empty)
            };
        }).ToList();
        var findingItemIds = items.Where(item =>
            CertificationPersonResultSemantics.IsFinding(item.AccessComparisonResult))
            .Select(item => item.Id).ToArray();
        var deviations = findingItemIds.Length == 0
            ? new List<AccessDeviation>()
            : await _db.AccessDeviations.AsNoTracking()
                .Where(deviation => deviation.CertificationItemId.HasValue
                    && findingItemIds.Contains(deviation.CertificationItemId.Value))
                .OrderBy(deviation => deviation.Id).ToListAsync(cancellationToken);
        var roleIds = items.Where(item => item.TechnicalRoleId.HasValue)
            .Select(item => item.TechnicalRoleId!.Value).Distinct().ToArray();
        var permissionIds = items.Where(item => item.TechnicalPermissionId.HasValue)
            .Select(item => item.TechnicalPermissionId!.Value).Distinct().ToArray();
        var roles = roleIds.Length == 0 ? new Dictionary<long, TechnicalRole>()
            : await _db.TechnicalRoles.AsNoTracking().Where(role => roleIds.Contains(role.Id))
                .ToDictionaryAsync(role => role.Id, cancellationToken);
        var permissions = permissionIds.Length == 0 ? new Dictionary<long, TechnicalPermission>()
            : await _db.TechnicalPermissions.AsNoTracking().Where(permission => permissionIds.Contains(permission.Id))
                .ToDictionaryAsync(permission => permission.Id, cancellationToken);
        var itemViews = CertificationRunItemViewProjector.Project(new CertificationRunItemProjectionSource
        {
            Run = accessibleRun.Value.Run, Campaign = accessibleRun.Value.Campaign,
            Items = items, AccessDeviations = deviations, AccessRemediationTasks = [],
            Persons = new Dictionary<long, Person>(), Accounts = accounts,
            TechnicalPlatforms = platforms, Applications = applications,
            Roles = roles, Permissions = permissions, TechnicalScopeApplications = technicalScopeApplications,
            PersonResults = [personResult]
        });
        return new CertificationPersonAccessDetail(
            runId,
            personResult,
            accesses.Where(x => CertificationPersonIncidentProjector.IsAccess(x.AccessKind))
                .Select(x => x with { IncidentId = CertificationPersonIncidentProjector.IncidentId(x, accesses) }).ToArray(),
            CertificationPersonIncidentProjector.Project(accesses, technicalScopeApplications))
        {
            Evaluations = accesses,
            AccessDeviations = itemViews.Deviations,
            MaxEvidenceAttachmentBytes = _maxCertificationAnnotationFileBytes
        };
    }

    public async Task<CertificationCampaignRunResult?> GetLatestRunAsync(
        CancellationToken cancellationToken = default
    )
    {
        using var readBudget=ReportReadBudget.Current is null?ReportReadBudget.Begin():null;
        var administrator = await CanReadAcrossCompaniesAsync(cancellationToken);
        var actorCompanyId = administrator ? null : await ResolveActorCompanyIdAsync(cancellationToken);
        if (!administrator && !actorCompanyId.HasValue)
        {
            return null;
        }

        var row = await (
                from run in _db.CertificationCampaignRuns.AsNoTracking()
                join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                    on run.CertificationCampaignId equals campaign.Id
                where !run.IsDeleted && (administrator || campaign.CompanyId == actorCompanyId)
                orderby run.StartedAt descending
                select new { Run = run, Campaign = campaign })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : await BuildRunResultAsync(row.Run, row.Campaign, cancellationToken);
    }

    public async Task<object?> GetCampaignDetailAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        var campaign = await FindAccessibleCampaignAsync(campaignId, cancellationToken);
        if (campaign is null)
        {
            return null;
        }

        var latestRun = await _db.CertificationCampaignRuns.AsNoTracking()
            .Where(x => x.CertificationCampaignId == campaign.Id)
            .OrderByDescending(x => x.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var itemQuery = _db.CertificationItems.AsNoTracking().Where(x => x.CertificationCampaignId == campaign.Id);
        if (latestRun is not null)
        {
            itemQuery = itemQuery.Where(x => x.CertificationCampaignRunId == latestRun.Id);
        }
        var items = await itemQuery.OrderBy(x => x.SequenceNumber).Take(5000).ToListAsync(cancellationToken);
        var itemIds = items.Select(x => x.Id).ToArray();

        var accessDeviations = itemIds.Length == 0
            ? new List<AccessDeviation>()
            : await _db.AccessDeviations.AsNoTracking()
                .Where(x => x.CertificationItemId.HasValue && itemIds.Contains(x.CertificationItemId.Value))
                .ToListAsync(cancellationToken);
        var accessRemediationTasks = itemIds.Length == 0
            ? new List<AccessRemediationTask>()
            : await _db.AccessRemediationTasks.AsNoTracking()
                .Where(x => x.CertificationItemId.HasValue && itemIds.Contains(x.CertificationItemId.Value))
                .ToListAsync(cancellationToken);
        var certificationEvidencePackage = latestRun is null
            ? null
            : await _db.CertificationEvidencePackages.AsNoTracking()
                .Where(x => x.CertificationCampaignRunId == latestRun.Id)
                .OrderByDescending(x => x.GeneratedAt)
                .FirstOrDefaultAsync(cancellationToken);

        var personIds = items.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value).Distinct().ToArray();
        var accountIds = items.Where(x => x.AccountId.HasValue).Select(x => x.AccountId!.Value).Distinct().ToArray();
        var businessApplicationIds = items.Where(x => x.BusinessApplicationId.HasValue).Select(x => x.BusinessApplicationId!.Value).Distinct().ToArray();
        var technicalPlatformIds = items.Where(x => x.TechnicalPlatformId.HasValue).Select(x => x.TechnicalPlatformId!.Value).Distinct().ToArray();

        var persons = personIds.Length == 0
            ? new Dictionary<long, Person>()
            : await _db.Persons.AsNoTracking().Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var accounts = accountIds.Length == 0
            ? new Dictionary<long, Account>()
            : await _db.Accounts.AsNoTracking().Where(x => accountIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var applications = businessApplicationIds.Length == 0
            ? new Dictionary<long, BusinessApplication>()
            : await _db.BusinessApplications.AsNoTracking().Where(x => businessApplicationIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var technicalPlatforms = technicalPlatformIds.Length == 0
            ? new Dictionary<long, TechnicalPlatform>()
            : await _db.TechnicalPlatforms.AsNoTracking().Where(x => technicalPlatformIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var technicalScopeApplications = latestRun is null
            ? Array.Empty<CertificationHierarchyTechnicalApplication>()
            : CertificationHierarchySnapshotReader.ReadTechnicalApplications(latestRun.ScopeSnapshotJson);

        var formalAssignments = personIds.Length == 0
            ? new List<FormalAssignment>()
            : await (
                from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
                join pair in _db.OrganizationUnitPositions.AsNoTracking() on assignment.OrganizationUnitPositionId equals pair.Id
                where !pair.IsDeleted && assignment.IsPrimary && personIds.Contains(assignment.PersonId)
                select new FormalAssignment(assignment.PersonId, assignment.Id, assignment.IsPrimary, pair.Id, pair.OrganizationUnitId, pair.PositionId))
                .ToListAsync(cancellationToken);
        var formalByPerson = formalAssignments.GroupBy(x => x.PersonId).ToDictionary(x => x.Key, x => x.First());
        var positionIds = formalAssignments.Select(x => x.PositionId).Distinct().ToArray();
        var positions = positionIds.Length == 0
            ? new Dictionary<long, Position>()
            : await _db.Positions.AsNoTracking().Where(x => positionIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var organizationUnitIds = formalAssignments.Select(x => x.OrganizationUnitId).Distinct().ToArray();
        var organizationUnits = organizationUnitIds.Length == 0
            ? new Dictionary<long, OrganizationUnit>()
            : await _db.OrganizationUnits.AsNoTracking().Where(x => organizationUnitIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var organizationUnitTypeIds = organizationUnits.Values.Select(x => x.OrganizationUnitTypeId).Distinct().ToArray();
        var organizationUnitTypes = organizationUnitTypeIds.Length == 0
            ? new Dictionary<long, OrganizationUnitType>()
            : await _db.OrganizationUnitTypes.AsNoTracking().Where(x => organizationUnitTypeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);

        return new
        {
            campaign = ToCampaignSummary(campaign, latestRun),
            campaignScope = Deserialize<object>(campaign.ScopeJson),
            run = latestRun is null
                ? null
                : (await ProjectRunSummaryAsync(
                    latestRun,
                    campaign.PublicId,
                    campaign.Name,
                    campaign.Code,
                    cancellationToken)) with { CampaignDeleted = campaign.IsDeleted },
            certificationEvidencePackage = certificationEvidencePackage is null ? null : new
            {
                id = certificationEvidencePackage.PublicId,
                certificationEvidencePackage.PackageNumber,
                certificationEvidencePackage.Name,
                certificationEvidencePackage.Status,
                certificationEvidencePackage.GeneratedAt,
                certificationEvidencePackage.IntegrityHash,
                certificationEvidencePackage.StorageReference
            },
            accessDeviations = accessDeviations.Select(x => new
            {
                id = x.PublicId,
                x.DeviationNumber,
                x.CertificationItemId,
                x.DeviationType,
                x.Status,
                x.Severity,
                x.Description,
                x.RecommendedAction
            }),
            accessRemediationTasks = accessRemediationTasks.Select(x => new
            {
                id = x.PublicId,
                x.TaskNumber,
                x.CertificationItemId,
                x.RemediationType,
                x.Status,
                x.RecommendedAction,
                x.IsDryRunOnly,
                x.EvidenceReference
            }),
            items = items.Select(item =>
            {
                var person = item.PersonId.HasValue ? persons.GetValueOrDefault(item.PersonId.Value) : null;
                var account = item.AccountId.HasValue ? accounts.GetValueOrDefault(item.AccountId.Value) : null;
                var application = item.BusinessApplicationId.HasValue ? applications.GetValueOrDefault(item.BusinessApplicationId.Value) : null;
                var technicalPlatform = item.TechnicalPlatformId.HasValue ? technicalPlatforms.GetValueOrDefault(item.TechnicalPlatformId.Value) : null;
                var discoveryPlatform = CertificationDiscoveryPlatformResolver.Resolve(item, technicalScopeApplications);
                var formalAssignment = person is not null ? formalByPerson.GetValueOrDefault(person.Id) : null;
                var position = formalAssignment is not null ? positions.GetValueOrDefault(formalAssignment.PositionId) : null;
                var organizationUnit = formalAssignment is not null ? organizationUnits.GetValueOrDefault(formalAssignment.OrganizationUnitId) : null;
                var organizationUnitType = organizationUnit is not null ? organizationUnitTypes.GetValueOrDefault(organizationUnit.OrganizationUnitTypeId) : null;
                var personName = person is null || string.IsNullOrWhiteSpace(person.FullName) ? person?.EmployeeNumber ?? string.Empty : person.FullName;
                var branchName = string.Equals(organizationUnitType?.Code, "BRANCH", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(organizationUnitType?.Name, "Sucursal", StringComparison.OrdinalIgnoreCase)
                    ? organizationUnit?.Name ?? string.Empty
                    : string.Empty;

                return new
                {
                    id = item.PublicId,
                    item.SequenceNumber,
                    item.PersonId,
                    personName,
                    employeeNumber = person?.EmployeeNumber ?? string.Empty,
                    item.AccountId,
                    accountName = account?.Username ?? (item.AccessKind == CertificationAccessKinds.PlatformAccount
                        ? item.AccessDisplayName : string.Empty),
                    accountDomain = account?.Domain ?? string.Empty,
                    technicalPlatformId = discoveryPlatform?.TechnicalPlatformId ?? item.TechnicalPlatformId,
                    technicalPlatformName = discoveryPlatform?.TechnicalPlatformName ?? technicalPlatform?.Name ?? string.Empty,
                    item.BusinessApplicationId,
                    applicationName = application?.Name ?? string.Empty,
                    applicationCode = application?.Code ?? string.Empty,
                    positionName = position?.Name ?? string.Empty,
                    organizationUnitName = organizationUnit?.Name ?? string.Empty,
                    organizationUnitTypeName = organizationUnitType?.Name ?? string.Empty,
                    branchName,
                    item.TechnicalRoleId,
                    item.TechnicalPermissionId,
                    item.AccessKind,
                    item.AccessCode,
                    item.AccessDisplayName,
                    item.AccessComparisonResult,
                    item.IsExpectedAccess,
                    item.IsObservedAccess,
                    item.Criticality,
                    item.EvaluationExplanation,
                    item.ExpectedAccessSourcesJson,
                    item.ObservedAccessSourcesJson,
                    item.AccessEvaluationEvidenceJson,
                    item.EvaluatedAt,
                    item.EvaluationVersion
                };
            }).ToList()
        };
    }

public async Task<CertificationExceptionResult> CreateExceptionsAsync(
        Guid runId,
        CertificationExceptionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync<CertificationExceptionResult>(_db, async ct =>
        {
            if (request.ItemIds is null || request.ItemIds.Count == 0)
            {
                throw new ArgumentException("Seleccione al menos un ítem de certificación.", nameof(request));
            }
            if (request.ItemIds.Count > 5_000)
            {
                throw new ArgumentException("Una operación de excepción no puede superar 5.000 ítems.", nameof(request));
            }

            var reason = (request.Reason ?? string.Empty).Trim();
            if (reason.Length == 0)
            {
                throw new ArgumentException("La excepción requiere un motivo.", nameof(request));
            }
            if (reason.Length > OperationReasonRules.MaximumLength)
            {
                throw new ArgumentException("El motivo no puede superar los 4000 caracteres.", nameof(request));
            }
            if (!_currentSysUser.SysUserPublicId.HasValue
                || !await _db.SysUsers.AsNoTracking().AnyAsync(x =>
                    x.PublicId == _currentSysUser.SysUserPublicId.Value
                    && x.IsActive
                    && !x.IsDeleted, ct))
            {
                throw new InvalidOperationException("No se pudo identificar al usuario que solicita la excepción de acceso.");
            }

            var run = await _db.CertificationCampaignRuns.FirstOrDefaultAsync(x => x.PublicId == runId, ct)
                ?? throw new KeyNotFoundException("No se encontró la ejecución de campaña.");
            var campaign = await _db.CertificationCampaigns.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == run.CertificationCampaignId, ct)
                ?? throw new KeyNotFoundException("No se encontró la campaña asociada.");

            var requestedIds = request.ItemIds.Distinct().ToArray();
            var items = await _db.CertificationItems
                .Where(x => x.CertificationCampaignRunId == run.Id && requestedIds.Contains(x.PublicId))
                .ToListAsync(ct);
            if (items.Count != requestedIds.Length)
            {
                throw new InvalidOperationException("Uno o más ítems no pertenecen a la ejecución seleccionada.");
            }
            if (items.Any(x => !x.AccountId.HasValue))
            {
                throw new InvalidOperationException("Uno o más ítems no identifican la Cuenta exacta sobre la que se solicita la excepción.");
            }

            var now = DateTimeOffset.UtcNow;
            var expiresAt = now.AddDays(Math.Clamp(request.ExpiresInDays, 1, 365));
            var itemIds = items.Select(x => x.Id).ToArray();
            var existing = await _db.AccessPolicyExceptions
                .Where(x => x.CertificationItemId.HasValue
                            && itemIds.Contains(x.CertificationItemId.Value)
                            && x.Status == "Active"
                            && x.ExpiresAt > now)
                .ToListAsync(ct);
            var existingByItem = existing
                .OrderByDescending(x => x.Id)
                .GroupBy(x => x.CertificationItemId!.Value)
                .ToDictionary(x => x.Key, x => x.First());

            var accessDeviations = await _db.AccessDeviations
                .Where(x => x.CertificationItemId.HasValue && itemIds.Contains(x.CertificationItemId.Value))
                .ToListAsync(ct);
            var deviationsByItem = accessDeviations
                .Where(x => x.CertificationItemId.HasValue)
                .GroupBy(x => x.CertificationItemId!.Value)
                .ToDictionary(x => x.Key, x => x.ToList());
            var accessRemediationTasks = await _db.AccessRemediationTasks
                .Where(x => x.CertificationItemId.HasValue && itemIds.Contains(x.CertificationItemId.Value))
                .ToListAsync(ct);
            await new AccessPolicyExceptionImpactService(_db).ValidateRemediationsAsync(accessRemediationTasks, ct);
            var remediationsByItem = accessRemediationTasks
                .Where(x => x.CertificationItemId.HasValue)
                .GroupBy(x => x.CertificationItemId!.Value)
                .ToDictionary(x => x.Key, x => x.ToList());

            var created = 0;
            var noticeTasks = new List<Guid>();
            var noticeAppliedChanges = false;
            var changeTasks = _tasks ?? new AccessChangeTaskApplicationService(_db, _currentSysUser);
            var lifecycle = new AccessPolicyExceptionLifecycleService(_db, changeTasks, _audit);
            foreach (var item in items)
            {
                deviationsByItem.TryGetValue(item.Id, out var itemDeviations);
                var deviation = itemDeviations?.FirstOrDefault();
                if (!existingByItem.TryGetValue(item.Id, out var effectiveException))
                {
                    var proposal = new AccessPolicyException
                    {
                        CertificationCampaignId = campaign.Id,
                        CertificationItemId = item.Id,
                        AccessDeviationId = deviation?.Id,
                        Justification = reason,
                        ExpiresAt = expiresAt,
                        ApprovedBySysUserId = null,
                        Status = "PendingApproval"
                    };
                    remediationsByItem.TryGetValue(item.Id, out var requestedRemediations);
                    var requested = await lifecycle.RequestChangeAsync(
                        null,
                        proposal,
                        new AccessPolicyExceptionChangeContext(
                            "CertificationCampaignRun",
                            requestedRemediations?.Select(x => x.Id).ToArray() ?? [],
                            itemDeviations?.Select(x => x.Id).ToArray() ?? [],
                            $"EXC-{run.RunNumber}-{item.PublicId:N}"),
                        ct, reason);
                    if ((int)requested.Status >= 400)
                    {
                        throw new InvalidOperationException(ReadUseCaseMessage(
                            requested.Value,
                            $"No se pudo registrar la solicitud de excepción para el ítem {item.PublicId:D}."));
                    }
                    if (requested.Value is AccessPolicyExceptionChangeRequestResult change) noticeTasks.Add(change.TaskId);
                    created++;
                    continue;
                }

                if (itemDeviations is not null)
                {
                    foreach (var finding in itemDeviations)
                    {
                        noticeAppliedChanges |= finding.Status != AccessDeviationStatuses.AcceptedRisk
                            || finding.ResolutionNotes != $"Excepción aprobada hasta {effectiveException.ExpiresAt:yyyy-MM-dd}: {effectiveException.Justification}";
                        finding.Status = AccessDeviationStatuses.AcceptedRisk;
                        finding.ResolutionNotes = $"Excepción aprobada hasta {effectiveException.ExpiresAt:yyyy-MM-dd}: {effectiveException.Justification}";
                        finding.UpdatedAt = now;
                    }
                }

                if (remediationsByItem.TryGetValue(item.Id, out var itemRemediations))
                {
                    foreach (var remediation in itemRemediations.Where(x => x.Status is AccessRemediationStatuses.Created
                                 or AccessRemediationStatuses.PendingApproval or AccessRemediationStatuses.Approved or AccessRemediationStatuses.Failed))
                    {
                        remediation.Status = AccessRemediationStatuses.Closed;
                        noticeAppliedChanges = true;
                        remediation.ResultSummary = "Excepción aprobada temporalmente.";
                        remediation.Comment = effectiveException.Justification;
                        remediation.EvidenceReference = $"EXC-{run.RunNumber}-{item.PublicId:N}";
                        remediation.UpdatedAt = now;
                    }
                }

            }

            await _db.SaveChangesAsync(ct);
            await _audit.WriteCapturedOperationReasonAsync(
                "CertificationExceptionsRequested",
                nameof(CertificationCampaignRun),
                run.PublicId,
                newValues: new { requested = requestedIds.Length, created, expiresAt },
                justification: reason,
                required: true,
                cancellationToken: ct,
                module: "CRT",
                category: "Certificacion",
                severity: "Information",
                message: "Se registraron solicitudes gobernadas de excepción con vencimiento y trazabilidad.");
            await CertificationExceptionBatchNotice.RegisterAsync(_db, run, noticeTasks, noticeAppliedChanges, ct);

            return new CertificationExceptionResult(
                run.PublicId,
                requestedIds.Length,
                created,
                expiresAt,
                $"Se registraron {created} solicitudes de excepción nuevas; {requestedIds.Length - created} ya estaban vigentes.");
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<CertificationBatchRemediationResult> RemediateRunAsync(
        Guid runId,
        string triggerSource,
        CancellationToken cancellationToken = default,
        IExecutionQueueService? queue = null,
        long? originId = null,
        IReadOnlyList<Guid>? taskIds = null)
    {
        var run = await ReadRemediationRunAsync(runId, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró la ejecución de campaña.");
        if (queue is null) throw new InvalidOperationException("No está disponible la cola de remediación.");
        if (!await CanRemediateRunAsync(run, cancellationToken))
            throw new InvalidOperationException("La ejecución ya no está disponible para remediar en lote.");

        var tasks = RemediationTasksForRun(run).AsNoTracking();
        if (taskIds is not null)
        {
            var selected = taskIds.ToArray();
            tasks = tasks.Where(task => selected.Contains(task.PublicId));
        }
        var selectedTasks = await tasks.OrderBy(task => task.Id)
            .Select(task => new { task.Id, task.PublicId }).ToArrayAsync(cancellationToken);
        var dispatcher = new AutomaticAccessRemediationDispatcher(_db, _audit, queue);
        var automaticDefault = await HasAutomaticDispatchDefaultAsync(cancellationToken);
        var queued = 0;
        var pendingReason = 0;
        var pendingApproval = 0;
        var failed = 0;
        foreach (var selectedTask in selectedTasks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
                {
                    var task = await RemediationTasksForRun(run).SingleOrDefaultAsync(x => x.Id == selectedTask.Id, ct);
                    if (task is null) return (Reason: false, Approval: false, Queued: false);
                    await _db.Entry(task).ReloadAsync(ct);
                    if (AccessRemediationReasonPending.IsPending(task)) return (Reason: true, Approval: false, Queued: false);
                    if (task.Status == AccessRemediationStatuses.PendingApproval) return (Reason: false, Approval: true, Queued: false);
                    return (Reason: false, Approval: false, Queued: CanDispatchFromBatch(task, automaticDefault) && await dispatcher.TryQueueAsync(
                        task, "CertificationRemediationConsole", ct, shouldResolveUndecided: true, originExecutionQueueItemId: originId));
                }, cancellationToken, IsolationLevel.Serializable);
                if (result.Reason) pendingReason++;
                if (result.Approval) pendingApproval++;
                if (result.Queued) queued++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                failed++;
                await _audit.WriteAsync("CertificationCampaignRunRemediationFailed", nameof(AccessRemediationTask), selectedTask.PublicId,
                    newValues: new { runId = run.PublicId, error = ExecutionFailureClassifier.SanitizeMessage(exception.Message), exceptionType = exception.GetType().Name },
                    cancellationToken: cancellationToken, module: "RMD", category: "Remediacion", severity: "Error",
                    message: "No se pudo procesar una tarea de remediación de la certificación.");
            }
        }

        await _audit.WriteAsync("CertificationCampaignRunRemediationProcessed", nameof(CertificationCampaignRun), run.PublicId,
            newValues: new { tasks = selectedTasks.Length, queued, pendingReason, pendingApproval, failed, triggerSource },
            cancellationToken: cancellationToken, module: "RMD", category: "Remediacion",
            severity: failed == 0 ? "Information" : "Warning", message: "El Worker procesó el despacho de remediaciones de la ejecución.");

        return new CertificationBatchRemediationResult(runId, selectedTasks.Length, 0, 0, pendingApproval, failed,
            failed == 0
                ? "Se procesó el despacho de remediaciones. Las tareas pendientes conservan sus requisitos."
                : "El procesamiento finalizó con tareas que requieren revisión.")
        {
            Queued = queued,
            PendingReason = pendingReason
        };
    }

    public async Task<UseCaseResponse> DeleteCampaignAsync(Guid campaignId, CancellationToken cancellationToken = default,
        string? operationReason = null)
    {
        var data = new EfApplicationDataSession(_db);
        var evaluator = new ResourcePermissionEvaluator(_db, _currentSysUser);
        await evaluator.RequireAsync([CertificationCampaignPermissions.Read, CertificationCampaignPermissions.Delete], cancellationToken);
        var access = new CertificationWorkbenchCampaignAccessService(data, _currentSysUser,
            new CertificationWorkbenchCurrentActorResolver(data, _currentSysUser), permissions: evaluator);
        var target = await access.LoadManagedCampaignAsync(campaignId, cancellationToken);
        if (target.Error is not null) return target.Error;

        return LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? await DeleteLocalCampaignAsync(campaignId, operationReason, key, cancellationToken)
            : await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(CertificationCampaign), ExecutionOperationTypes.Delete)], false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            return await DeleteCampaignCoreAsync(campaignId, reason, requirements, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> DeleteCampaignCoreAsync(
        Guid campaignId,
        string? operationReason,
        OperationReasonRequirements reasonRequirements,
        CancellationToken cancellationToken = default
    )
    {
        var mode = await RequireLifecycleTasks().ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.CertificationCampaignEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteCampaignAsync(_db, _audit, campaignId, null, null, cancellationToken, operationReason, reasonRequirements)
            : await PrepareGovernedCampaignDeleteAsync(campaignId, operationReason, reasonRequirements, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyDeleteCampaignByInternalIdAsync(
        long internalCampaignId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteCampaignAsync(_db, _audit, null, internalCampaignId, executionQueueItemId, cancellationToken);
    }

    public async Task<UseCaseResponse?> ValidateCampaignMutationAsync(
        Guid campaignId,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == campaignId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue)
        {
            return null;
        }

        var taskId = await PendingCampaignDeletionTaskIdAsync(internalId.Value, cancellationToken);
        return taskId.HasValue
            ? new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "entity-delete-pending",
                entity = ModelActionExecutionPolicies.CertificationCampaignEntityType,
                deletionTaskId = taskId,
                message = "La campaña tiene una eliminación pendiente y no puede modificarse, programarse ni ejecutarse."
            })
            : null;
    }

    internal async Task<UseCaseResponse> DeleteLocalCampaignAsync(Guid campaignId, string? reason, Guid key, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(CertificationCampaign), ExecutionOperationTypes.Delete)], false, ct);
        reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
        var result = await PrepareGovernedCampaignDeleteAsync(campaignId, reason, requirements, ct, key);
        return await ((AccessChangeTaskApplicationService)RequireLifecycleTasks()).FinishLocalDeletionAsync(result, ct);
    }

    internal static Task<string> ApplyLocalCampaignDeletionAsync(SataxisDbContext db, IAuditWriter audit,
        ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<CertificationCampaign>(db, request,
            () => ApplyDeleteCampaignAsync(db, audit, null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedCampaignDeleteAsync(
        Guid campaignId,
        string? operationReason,
        OperationReasonRequirements reasonRequirements,
        CancellationToken cancellationToken,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var campaign = await _db.CertificationCampaigns.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == campaignId && !x.CreationPending, ct);
            if (campaign is null)
            {
                return UseCaseResponse.NotFound("No se encontró la campaña de certificación.");
            }
            if (campaign.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = campaign.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingCampaignDeletionTaskIdAsync(campaign.Id, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingCampaignDelete(campaign.PublicId, pendingTaskId.Value);
            }
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(CertificationCampaign), campaign.Id, ct))
                return UseCaseResponse.Conflict("La Campaña tiene otro cambio pendiente. Resuélvalo antes de eliminarla.");

            var blocked = await ValidateCampaignDeleteBlockersAsync(_db, campaign, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = CampaignLifecycleSnapshot(campaign);
            var after = before with { IsDeleted = true };
            var response = await LocalCatalogDeletion.PrepareAsync(RequireLifecycleTasks(), campaign, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.CertificationCampaignEntityType,
                    campaign.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar campaña de certificación",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false),
                ct);
            if (response.Value is AccessChangeTaskDto task)
            {
                if (submissionKey is null)
                    await GovernedCommandApplicationCheckpoint.CaptureAsync<CertificationCampaign>(_db, task.InternalId, campaign.Id, ct);
                await _audit.WriteCapturedChangeAsync("RequestCertificationCampaignDeletion", nameof(CertificationCampaign),
                    campaign.PublicId, before, after, new { TaskId = task.Id }, operationReason ?? string.Empty,
                    reasonRequirements.EffectiveMode == OperationReasonMode.Required, ct,
                    module: "CRT", category: "Certificación");
            }
            return response;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private static async Task<UseCaseResponse> ApplyDeleteCampaignAsync(
        SataxisDbContext db, IAuditWriter audit,
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        OperationReasonRequirements? reasonRequirements = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var campaign = publicId.HasValue
                ? await db.CertificationCampaigns.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await db.CertificationCampaigns.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (campaign is null)
            {
                return UseCaseResponse.NotFound("No se encontró la campaña de certificación.");
            }
            await db.Entry(campaign).ReloadAsync(ct);
            GovernedCommandApplicationCheckpoint? checkpoint = null;
            OperationReasonContinuation? inheritedReason = local is null ? null : ModelDefinitionApplication.FromRequest(local).OperationReason;
            if (executionQueueItemId.HasValue)
            {
                var origin = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                    .Where(item => item.Id == executionQueueItemId.Value)
                    .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(ct);
                inheritedReason = OperationReasonContinuation.FromPayload(origin.PayloadJson, origin.PublicId)
                    ?? throw new InvalidOperationException("La baja aprobada de la Campaña no conserva la procedencia de Motivo.");
                var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == executionQueueItemId
                    && x.EntityType == nameof(CertificationCampaign) && x.EntityId == campaign.Id && !x.IsDeleted, ct);
                checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(db, executionQueueItemId, nameof(CertificationCampaign), campaign.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.Delete], ct);
                checkpoint.RequireOperations([ExecutionOperationTypes.Delete]);
                if (checkpoint.Applied) return UseCaseResponse.Ok(new { deleted = false, id = campaign.PublicId, reason = "already-applied" });
                checkpoint.RequireVersion(campaign.RowVersion);
            }
            else if (local is null && await GovernedCatalogCommand.PendingAsync(db, nameof(CertificationCampaign), campaign.Id, ct))
                return UseCaseResponse.Conflict("La Campaña tiene un cambio pendiente. Conserve su trabajo original antes de eliminarla.");
            if (campaign.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = campaign.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blocked = await ValidateCampaignDeleteBlockersAsync(db, campaign, ct);
            if (blocked is not null)
            {
                return blocked;
            }

            var before = CampaignLifecycleSnapshot(campaign);
            LocalCatalogDeletion.Require(local, campaign, before, before with { IsDeleted = true });
            var now = DateTimeOffset.UtcNow;
            campaign.IsDeleted = true;
            campaign.DeletedAt = now;
            campaign.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            var after = new { snapshot = CampaignLifecycleSnapshot(campaign), executionQueueItemId };
            if (inheritedReason is not null)
                await audit.WriteOperationReasonAsync("Delete", nameof(CertificationCampaign), campaign.PublicId,
                    before, after, inheritedReason.Reason, inheritedReason.Context, ct,
                    module: "CRT", category: "Certificación",
                    message: "Se eliminó lógicamente la campaña sin modificar su historia.");
            else
                await audit.WriteCapturedOperationReasonAsync("Delete", nameof(CertificationCampaign), campaign.PublicId,
                    before, after, operationReason ?? string.Empty,
                    reasonRequirements?.EffectiveMode == OperationReasonMode.Required, ct,
                    module: "CRT", category: "Certificación",
                    message: "Se eliminó lógicamente la campaña sin modificar su historia.");
            if (checkpoint is not null) await checkpoint.CompleteAsync(db, [], ct);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(db, campaign, [ExecutionOperationTypes.Delete], ct, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new
            {
                deleted = true,
                id = campaign.PublicId,
                executionQueueItemId,
                message = "La campaña de certificación fue eliminada lógicamente."
            });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private static async Task<UseCaseResponse?> ValidateCampaignDeleteBlockersAsync(
        SataxisDbContext db,
        CertificationCampaign campaign,
        CancellationToken cancellationToken
    )
    {
        var pendingChange = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == nameof(CertificationCampaign) && x.EntityId == campaign.Id
                && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle && x.OperationType != ExecutionOperationTypes.Delete
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed))
            .Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(cancellationToken);
        if (pendingChange.HasValue)
            return new UseCaseResponse(UseCaseHttpStatus.Conflict, new { code = "entity-change-pending", taskId = pendingChange.Value,
                message = "La Campaña tiene un cambio gobernado pendiente y no puede eliminarse." });

        var runIds = db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.CertificationCampaignId == campaign.Id).Select(x => x.Id);
        var runCount = await db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => x.CertificationCampaignId == campaign.Id
                && (x.Status == CertificationCampaignRunStatuses.Running || x.Status == CertificationCampaignRunStatuses.Paused), cancellationToken);
        var activeExecutionCount = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted
                             && ((x.EntityType == nameof(CertificationCampaign) && x.EntityId == campaign.Id)
                                 || (x.EntityType == nameof(CertificationCampaignRun) && x.EntityId.HasValue && runIds.Contains(x.EntityId.Value)))
                             && (x.JobType == CertificationCampaignQueueJobTypes.Execute
                                 || x.JobType == CertificationCampaignQueueJobTypes.RetryFailedSources
                                 || x.JobType == CertificationCampaignQueueJobTypes.RemediateRun)
                             && (x.Status == ExecutionQueueStatuses.Paused
                                 || x.Status == ExecutionQueueStatuses.Scheduled
                                 || x.Status == ExecutionQueueStatuses.Queued
                                 || x.Status == ExecutionQueueStatuses.Retry
                                 || x.Status == ExecutionQueueStatuses.Running), cancellationToken);
        var blockReason = CertificationCampaignDeletionPolicy.GetBlockReason(campaign.Status, campaign.RecurrenceStatus,
            runCount > 0, activeExecutionCount > 0);
        if (blockReason is null)
        {
            return null;
        }

        return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
        {
            code = "certification-campaign-has-active-work",
            entity = ModelActionExecutionPolicies.CertificationCampaignEntityType,
            blockers = new[]
            {
                new { entity = nameof(CertificationCampaignRun), field = nameof(CertificationCampaignRun.CertificationCampaignId), count = runCount },
                new { entity = nameof(ExecutionQueueItem), field = nameof(ExecutionQueueItem.EntityId), count = activeExecutionCount }
            }.Where(x => x.count > 0).ToArray(),
            message = blockReason
        });
    }

    private async Task<Guid?> PendingCampaignDeletionTaskIdAsync(
        long campaignId,
        CancellationToken cancellationToken
    )
    {
        var publicId = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
            .Where(campaign => campaign.Id == campaignId)
            .Select(campaign => (Guid?)campaign.PublicId)
            .SingleOrDefaultAsync(cancellationToken);
        if (!publicId.HasValue)
        {
            return null;
        }

        var operations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.CertificationCampaignEntityType,
            new Dictionary<long, Guid> { [campaignId] = publicId.Value },
            cancellationToken);
        return (operations.GetValueOrDefault(campaignId) ?? [])
            .FirstOrDefault(IsActiveCampaignDeletion)?.TaskId;
    }

    private static bool IsActiveCampaignDeletion(GovernedOperationSummaryDto operation)
    {
        return operation.OperationType == ExecutionOperationTypes.Delete
            && (operation.BlocksEntityOperations);
    }

    private async Task ThrowIfCampaignDeletionPendingAsync(
        long campaignId,
        CancellationToken cancellationToken
    )
    {
        if (await PendingCampaignDeletionTaskIdAsync(campaignId, cancellationToken) is not null)
        {
            throw new InvalidOperationException("La campaña tiene una eliminación pendiente y no puede ejecutarse.");
        }
    }

    private IAccessChangeTaskApplicationService RequireLifecycleTasks()
    {
        return _tasks ?? throw new InvalidOperationException("El gobierno de campañas de certificación no está disponible.");
    }

    private static UseCaseResponse PendingCampaignDelete(
        Guid id,
        Guid taskId
    )
    {
        return new(UseCaseHttpStatus.Conflict, new
        {
            code = "entity-delete-pending",
            entity = ModelActionExecutionPolicies.CertificationCampaignEntityType,
            id,
            deletionTaskId = taskId,
            message = "La campaña de certificación ya tiene una eliminación pendiente."
        });
    }

    private static CertificationCampaignLifecycleSnapshot CampaignLifecycleSnapshot(
        CertificationCampaign campaign
    )
    {
        return new(
            campaign.Id,
            campaign.PublicId,
            campaign.Code,
            campaign.Name,
            campaign.Status,
            campaign.RecurrenceStatus,
            campaign.IsDeleted);
    }

    private sealed record CertificationCampaignLifecycleSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        string Status,
        string RecurrenceStatus,
        bool IsDeleted
    );

    private async Task<CertificationCampaignRunResult> BuildRunResultAsync(
        CertificationCampaignRun run,
        CertificationCampaign? campaign,
        CancellationToken cancellationToken
    )
    {
        var items = await _db.CertificationItems.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == run.Id)
            .OrderBy(x => x.SequenceNumber)
            .ToListAsync(cancellationToken);
        var itemIds = items.Select(x => x.Id).ToArray();

        var accessDeviations = itemIds.Length == 0
            ? new List<AccessDeviation>()
            : await _db.AccessDeviations.AsNoTracking()
                .Where(x => x.CertificationItemId.HasValue && itemIds.Contains(x.CertificationItemId.Value))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);
        var accessRemediationTasks = itemIds.Length == 0
            ? new List<AccessRemediationTask>()
            : await _db.AccessRemediationTasks.AsNoTracking()
                .Where(x => x.CertificationItemId.HasValue && itemIds.Contains(x.CertificationItemId.Value))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);

        var personIds = items
            .Where(item => item.PersonId.HasValue)
            .Select(item => item.PersonId!.Value)
            .Distinct()
            .ToArray();
        var accountIds = items
            .Where(item => item.AccountId.HasValue)
            .Select(item => item.AccountId!.Value)
            .Distinct()
            .ToArray();
        var technicalPlatformIds = items
            .Where(item => item.TechnicalPlatformId.HasValue)
            .Select(item => item.TechnicalPlatformId!.Value)
            .Distinct()
            .ToArray();
        var businessApplicationIds = items
            .Where(item => item.BusinessApplicationId.HasValue)
            .Select(item => item.BusinessApplicationId!.Value)
            .Distinct()
            .ToArray();
        var roleIds = items
            .Where(item => item.TechnicalRoleId.HasValue)
            .Select(item => item.TechnicalRoleId!.Value)
            .Distinct()
            .ToArray();
        var permissionIds = items
            .Where(item => item.TechnicalPermissionId.HasValue)
            .Select(item => item.TechnicalPermissionId!.Value)
            .Distinct()
            .ToArray();

        var persons = personIds.Length == 0
            ? new Dictionary<long, Person>()
            : await _db.Persons.AsNoTracking()
                .Where(person => personIds.Contains(person.Id))
                .ToDictionaryAsync(
                    person => person.Id,
                    cancellationToken);
        var accounts = accountIds.Length == 0
            ? new Dictionary<long, Account>()
            : await _db.Accounts.AsNoTracking()
                .Where(account => accountIds.Contains(account.Id))
                .ToDictionaryAsync(
                    account => account.Id,
                    cancellationToken);
        var technicalPlatforms = technicalPlatformIds.Length == 0
            ? new Dictionary<long, TechnicalPlatform>()
            : await _db.TechnicalPlatforms.AsNoTracking()
                .Where(platform => technicalPlatformIds.Contains(platform.Id))
                .ToDictionaryAsync(
                    platform => platform.Id,
                    cancellationToken);
        var applications = businessApplicationIds.Length == 0
            ? new Dictionary<long, BusinessApplication>()
            : await _db.BusinessApplications.AsNoTracking()
                .Where(application => businessApplicationIds.Contains(application.Id))
                .ToDictionaryAsync(
                    application => application.Id,
                    cancellationToken);
        var roles = roleIds.Length == 0
            ? new Dictionary<long, TechnicalRole>()
            : await _db.TechnicalRoles.AsNoTracking()
                .Where(role => roleIds.Contains(role.Id))
                .ToDictionaryAsync(
                    role => role.Id,
                    cancellationToken);
        var permissions = permissionIds.Length == 0
            ? new Dictionary<long, TechnicalPermission>()
            : await _db.TechnicalPermissions.AsNoTracking()
                .Where(permission => permissionIds.Contains(permission.Id))
                .ToDictionaryAsync(
                    permission => permission.Id,
                    cancellationToken);
        var technicalScopeApplications = CertificationHierarchySnapshotReader.ReadTechnicalApplications(
            run.ScopeSnapshotJson);
        var personResults = await BuildPersonResultsAsync(
            run,
            campaign?.CompanyId,
            cancellationToken);
        var itemViews = CertificationRunItemViewProjector.Project(
            new CertificationRunItemProjectionSource
            {
                Run = run,
                Campaign = campaign,
                Items = items,
                AccessDeviations = accessDeviations,
                AccessRemediationTasks = accessRemediationTasks,
                Persons = persons,
                Accounts = accounts,
                TechnicalPlatforms = technicalPlatforms,
                Applications = applications,
                Roles = roles,
                Permissions = permissions,
                TechnicalScopeApplications = technicalScopeApplications,
                PersonResults = personResults
            });

        var eventRows = await _db.CertificationCampaignEvents.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == run.Id)
            .OrderBy(x => x.OccurredAt).ThenBy(x => x.Id)
            .Select(x => new { x.OccurredAt, x.Stage, x.Message })
            .ToListAsync(cancellationToken);
        var events = eventRows
            .Select(item => new CertificationRunEventView(
                item.OccurredAt,
                item.Stage,
                CertificationRunEventView.ResolveTitle(item.Stage),
                item.Message))
            .ToList();
        var evidenceSourceResults = Deserialize<List<CertificationEvidenceSourceResult>>(run.EvidenceSourcesJson)
                                    ?? new List<CertificationEvidenceSourceResult>();
        var evidenceSources = await ReadRunEvidenceSourceViewsAsync(run, cancellationToken);
        var evidencePackage = await _db.CertificationEvidencePackages.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == run.Id)
            .OrderByDescending(x => x.GeneratedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return new CertificationCampaignRunResult(
            await ProjectRunDetailSummaryAsync(run, campaign, cancellationToken),
            itemViews.Evaluations,
            itemViews.Deviations,
            itemViews.Remediations,
            events.Select(x => x.Message).ToList(),
            evidenceSources,
            CertificationEvidencePackageViewProjector.Project(evidencePackage),
            Deserialize<object>(
                CertificationScopeSnapshotProjector.ToPublicJson(run.ScopeSnapshotJson)),
            personResults,
            events,
            await CertificationScopeSelectionSummaryBuilder.ReadAsync(
                run.ScopeSnapshotJson, _scopeResolver, cancellationToken),
            CertificationRunOverviewProjector.Project(itemViews.Evaluations, personResults, evidenceSourceResults),
            CertificationRunCoverageProjector.Project(itemViews.Evaluations, personResults, technicalScopeApplications),
            CertificationRunIncidentProjector.Project(itemViews.Evaluations, personResults, itemViews.Deviations, technicalScopeApplications));
    }

    private async Task<Guid?> ResolveRecordedCertificationQueueItemIdAsync(
        long runId,
        CancellationToken cancellationToken)
    {
        var details = await _db.CertificationCampaignEvents.AsNoTracking()
            .Where(item => item.CertificationCampaignRunId == runId && item.Stage == "EvaluationStarted")
            .OrderBy(item => item.Id)
            .Select(item => item.DetailsJson)
            .FirstOrDefaultAsync(cancellationToken);
        return ReadRecordedCertificationQueueItemId(details);
    }

    private static Guid? ReadRecordedCertificationQueueItemId(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return null;
        try
        {
            using var document = JsonDocument.Parse(details);
            return document.RootElement.TryGetProperty("executionQueueItemPublicId", out var property)
                && property.ValueKind == JsonValueKind.String
                && Guid.TryParse(property.GetString(), out var id)
                && id != Guid.Empty
                ? id
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private Task<Guid?> ResolveLatestRetryQueueItemIdAsync(
        Guid runId,
        CancellationToken cancellationToken)
    {
        var payloadRunId = $"\"runId\":\"{runId}\"";
        return _db.ExecutionQueueItems.AsNoTracking()
            .Where(item => !item.IsDeleted
                           && item.JobType == CertificationCampaignQueueJobTypes.RetryFailedSources
                           && item.EntityType == nameof(CertificationCampaignRun)
                           && item.PayloadJson.Contains(payloadRunId))
            .OrderByDescending(item => item.Id)
            .Select(item => (Guid?)item.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<Guid?> ResolveLegacyCertificationQueueItemIdAsync(
        CertificationCampaignRun run,
        CancellationToken cancellationToken)
    {
        if (!run.FinishedAt.HasValue)
        {
            return null;
        }

        var candidates = _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted
                           && item.StartedAt.HasValue
                           && item.StartedAt <= run.StartedAt
                           && item.FinishedAt >= run.FinishedAt);
        if (run.RetryOfCertificationCampaignRunId.HasValue)
        {
            var previousRunId = await _db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters()
                .Where(previous => previous.Id == run.RetryOfCertificationCampaignRunId.Value)
                .Select(previous => previous.PublicId)
                .FirstOrDefaultAsync(cancellationToken);
            if (previousRunId == Guid.Empty)
            {
                return null;
            }
            var payloadRunId = $"\"runId\":\"{previousRunId}\"";
            candidates = candidates.Where(item => item.JobType == CertificationCampaignQueueJobTypes.RetryFailedSources
                                                  && item.PayloadJson.Contains(payloadRunId));
        }
        else
        {
            candidates = candidates.Where(item => item.JobType == CertificationCampaignQueueJobTypes.Execute
                                                  && item.EntityType == nameof(CertificationCampaign)
                                                  && item.EntityId == run.CertificationCampaignId);
        }

        var ids = await candidates.Select(item => item.PublicId).Take(2).ToArrayAsync(cancellationToken);
        return ids.Length == 1 ? ids[0] : null;
    }

    private async Task<CertificationUnclassifiedExternalAccessPage?> ReadUnclassifiedExternalAccessesAsync(
        Guid runId,
        int requestedPage,
        int requestedPageSize,
        Guid? connectorId,
        CancellationToken cancellationToken,
        Guid? personId,
        string? nodeKey,
        PersonQueryTables? historicalLookup)
    {
        using var budget=ReportReadBudget.Begin();
        var accessibleRun = _db.Database.IsSqlServer()
            ? await FindAccessibleSummaryRunAsync(runId,cancellationToken)
            : await FindAccessibleRunAsync(runId, cancellationToken);
        if (accessibleRun is null)
        {
            return null;
        }
        var frozenPeopleAvailable = TryReadPersonContexts(accessibleRun.Value.Run.ScopeSnapshotJson, out var frozenPeople);
        if(historicalLookup is not null) frozenPeopleAvailable=true;
        CertificationPersonContextSnapshot? frozenPerson = null;
        CertificationHierarchyBranch? branch = null;
        if (personId.HasValue)
        {
            frozenPerson = historicalLookup is not null
                ? await ReadHistoricalPersonByPublicIdAsync(historicalLookup,personId.Value,cancellationToken)
                : frozenPeopleAvailable
                ? frozenPeople.SingleOrDefault(x => x.PersonPublicId == personId.Value) : null;
            if (frozenPerson is null) return null;
            if (!string.IsNullOrWhiteSpace(nodeKey))
            {
                branch = await ResolveHierarchyPersonBranchAsync(accessibleRun.Value.Run.Id,nodeKey,frozenPerson,
                    CertificationHierarchySnapshotReader.ReadTechnicalApplications(accessibleRun.Value.Run.ScopeSnapshotJson),cancellationToken);
                if (branch is null) return null;
            }
        }
        else if (!string.IsNullOrWhiteSpace(nodeKey)) return null;
        var sources = Deserialize<List<CertificationEvidenceSourceResult>>(accessibleRun.Value.Run.EvidenceSourcesJson)
                      ?? new List<CertificationEvidenceSourceResult>();
        var connectorRunPublicIds = sources.Where(x => x.RunId.HasValue
                && (!connectorId.HasValue || x.ConnectorId == connectorId.Value))
            .Select(x => x.RunId!.Value).Distinct().ToArray();
        var pageSize = Math.Clamp(requestedPageSize, 1, 100);
        var requested = Math.Max(requestedPage, 1);
        if (connectorRunPublicIds.Length == 0)
        {
            return new CertificationUnclassifiedExternalAccessPage(1, pageSize, 0,
                Array.Empty<CertificationUnclassifiedExternalAccessView>());
        }

        var runs = await _db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters()
            .Where(x => connectorRunPublicIds.Contains(x.PublicId))
            .Select(x => new
            {
                x.Id,
                x.ConnectorId,
                PlatformId = x.TechnicalPlatformId
            })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var runIds = runs.Keys.ToArray();
        var scope = CertificationScope.Parse(accessibleRun.Value.Run.ScopeSnapshotJson);
        if (scope.PersonIds.Count == 0 && scope.AccountIds.Count == 0
            && accessibleRun.Value.Run.ScopeSnapshotJson.Contains("\"scopeResolutionContract\"", StringComparison.OrdinalIgnoreCase))
        {
            return new CertificationUnclassifiedExternalAccessPage(1, pageSize, 0,
                Array.Empty<CertificationUnclassifiedExternalAccessView>());
        }
        var query = _db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters()
            .Where(x => runIds.Contains(x.ConnectorRunId)
                && !x.TechnicalRoleId.HasValue && !x.TechnicalPermissionId.HasValue);
        if (frozenPeopleAvailable)
        {
            if(historicalLookup is not null)
            {
                // Identificador interno generado por PersonQueryTables.Create;
                // ningún nombre de tabla proviene de la solicitud.
                var capturedPeopleSql=$"SELECT PersonId AS [Value] FROM {historicalLookup.Keys}";
                var capturedPeople=_db.Database.SqlQueryRaw<long>(capturedPeopleSql);
                query=query.Where(x=>x.PersonId.HasValue&&capturedPeople.Contains(x.PersonId.Value)
                    ||!x.PersonId.HasValue&&x.AccountId.HasValue&&scope.AccountIds.Contains(x.AccountId.Value));
            }
            else
            {
                var capturedPeople = frozenPeople.Select(x => x.PersonId).ToArray();
                query = query.Where(x => x.PersonId.HasValue && capturedPeople.Contains(x.PersonId.Value)
                    || !x.PersonId.HasValue && x.AccountId.HasValue && scope.AccountIds.Contains(x.AccountId.Value));
            }
        }
        if (scope.PersonIds.Count > 0)
        {
            query = query.Where(x => x.PersonId.HasValue && scope.PersonIds.Contains(x.PersonId.Value)
                || !x.PersonId.HasValue && x.AccountId.HasValue && scope.AccountIds.Contains(x.AccountId.Value));
        }
        if (frozenPerson is not null)
        {
            var capturedPersonId = frozenPerson.PersonId;
            query = query.Where(x => x.PersonId == capturedPersonId);
        }
        if (branch?.TechnicalPlatformId is long branchPlatformId)
            query = query.Where(x => x.TechnicalPlatformId == branchPlatformId);
        if (branch?.BusinessApplicationId is long branchApplicationId)
            query = query.Where(x => x.BusinessApplicationId == branchApplicationId);
        if (scope.AccountIds.Count > 0)
        {
            query = query.Where(x => x.AccountId.HasValue && scope.AccountIds.Contains(x.AccountId.Value));
        }
        if (scope.TechnicalPlatformIds.Count > 0)
        {
            query = query.Where(x => x.TechnicalPlatformId.HasValue
                && scope.TechnicalPlatformIds.Contains(x.TechnicalPlatformId.Value));
        }
        if (!frozenPeopleAvailable && accessibleRun.Value.Run.CompanyIdSnapshot is { } companyId)
        {
            query = query.Where(x => x.PersonId.HasValue
                && _db.Persons.IgnoreQueryFilters().Any(person => person.Id == x.PersonId.Value
                    && person.CompanyId == companyId));
        }
        var totalCount = await query.CountAsync(cancellationToken);
        var page = Math.Min(requested, Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize)));
        var observations = await query
            .OrderBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        if (observations.Count == 0)
        {
            return new CertificationUnclassifiedExternalAccessPage(page, pageSize, totalCount,
                Array.Empty<CertificationUnclassifiedExternalAccessView>());
        }

        var accountIds = observations.Where(x => x.AccountId.HasValue)
            .Select(x => x.AccountId!.Value).Distinct().ToArray();
        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => accountIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var personIds = observations.Select(x => x.PersonId)
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var persons = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => personIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var platformIds = observations.Select(x => x.TechnicalPlatformId)
            .Concat(runs.Values.Select(x => (long?)x.PlatformId))
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var platforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(x => platformIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var connectorIds = runs.Values.Select(x => x.ConnectorId).Distinct().ToArray();
        var connectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => connectorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        if(historicalLookup is not null)
            frozenPeople=await ReadRunContextSubsetAsync(historicalLookup,personIds,cancellationToken);
        var items = observations.Select(observation =>
        {
            runs.TryGetValue(observation.ConnectorRunId, out var sourceRun);
            accounts.TryGetValue(observation.AccountId ?? 0, out var account);
            persons.TryGetValue(observation.PersonId ?? 0, out var person);
            var capturedPerson = frozenPeopleAvailable
                ? frozenPeople.FirstOrDefault(x => x.PersonId == observation.PersonId) : null;
            platforms.TryGetValue(observation.TechnicalPlatformId ?? sourceRun?.PlatformId ?? 0, out var platform);
            connectors.TryGetValue(sourceRun?.ConnectorId ?? 0, out var connector);
            return new CertificationUnclassifiedExternalAccessView(
                capturedPerson?.PersonName ?? person?.FullName ?? "Sin Identidad asociada",
                account?.Username ?? "Sin Cuenta asociada",
                platform?.Name ?? "Plataforma no identificada",
                connector?.Name ?? "Conector no identificado",
                observation.TechnicalAccessCode,
                observation.ExternalTechnicalAccessId,
                observation.Source switch
                {
                    "ADAccessUnmapped" or "SQLUnmapped" => "Sin correspondencia",
                    "ADAccessAmbiguous" or "SQLAmbiguous" => "Correspondencia ambigua",
                    _ => "Clasificación pendiente"
                }, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes($"{runId:N}|{observation.Id}"))).ToLowerInvariant(),
                capturedPerson?.PersonPublicId ?? person?.PublicId);
        }).ToArray();
        return new CertificationUnclassifiedExternalAccessPage(page, pageSize, totalCount, items);
    }

    private async Task<(CertificationCampaignRun Run, CertificationCampaign Campaign)?> FindAccessibleRunAsync(
        Guid runId,
        CancellationToken cancellationToken
    )
    {
        var administrator = await CanReadAcrossCompaniesAsync(cancellationToken);
        var actorCompanyId = administrator ? null : await ResolveActorCompanyIdAsync(cancellationToken);
        if (!administrator && !actorCompanyId.HasValue)
        {
            return null;
        }

        var row = await (
            from run in _db.CertificationCampaignRuns.AsNoTracking()
            join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                on run.CertificationCampaignId equals campaign.Id
            where !run.IsDeleted && run.PublicId == runId
                  && (administrator || campaign.CompanyId == actorCompanyId)
            select new { Run = run, Campaign = campaign })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : (row.Run, row.Campaign);
    }

    private async Task<CertificationCampaign?> FindAccessibleCampaignAsync(
        Guid campaignId,
        CancellationToken cancellationToken
    )
    {
        var administrator = await CanReadAcrossCompaniesAsync(cancellationToken);
        var actorCompanyId = administrator ? null : await ResolveActorCompanyIdAsync(cancellationToken);
        if (!administrator && !actorCompanyId.HasValue)
        {
            return null;
        }

        return await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                campaign => campaign.PublicId == campaignId
                            && (administrator || campaign.CompanyId == actorCompanyId),
                cancellationToken);
    }

    private async Task<HashSet<string>> ReadCertificationGrantsAsync(CancellationToken ct) =>
        (await new ResourcePermissionEvaluator(_db, _currentSysUser).ReadCurrentAsync(ct)).ToHashSet(StringComparer.Ordinal);

    private async Task<bool> CanReadAcrossCompaniesAsync(CancellationToken ct) =>
        (await ReadCertificationGrantsAsync(ct)).Contains(CertificationCampaignPermissions.ReadAcrossCompanies);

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

    private async Task<CertificationItem?> FindAccessibleItemAsync(
        Guid runId,
        Guid itemId,
        CancellationToken cancellationToken
    )
    {
        var accessibleRun = await FindAccessibleRunAsync(runId, cancellationToken);
        if (accessibleRun is null)
        {
            return null;
        }
        return await _db.CertificationItems.AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.PublicId == itemId
                     && x.CertificationCampaignRunId == accessibleRun.Value.Run.Id,
                cancellationToken);
    }

    private async Task<SysUser> RequireAnnotationAuthorAsync(
        CertificationItem item,
        CancellationToken cancellationToken
    )
    {
        var actor = _currentSysUser.SysUserPublicId.HasValue
            ? await _db.SysUsers.AsNoTracking().FirstOrDefaultAsync(
                x => x.PublicId == _currentSysUser.SysUserPublicId.Value
                     && x.IsActive,
                cancellationToken)
            : null;
        if (actor is null)
        {
            throw new UnauthorizedAccessException("No se pudo identificar al usuario que intenta agregar la anotación.");
        }
        var canAnnotateForOtherVerifiers = (await ReadCertificationGrantsAsync(cancellationToken))
            .Contains(CertificationCampaignRunPermissions.AnnotateOtherVerifiers);
        var verifierPersonId = await _db.CertificationCampaignRuns.AsNoTracking()
            .Where(x => x.Id == item.CertificationCampaignRunId)
            .Select(x => x.OwnerPersonIdSnapshot)
            .FirstOrDefaultAsync(cancellationToken);
        if (!canAnnotateForOtherVerifiers && (!actor.PersonId.HasValue || actor.PersonId != verifierPersonId))
        {
            throw new UnauthorizedAccessException("No sos la Identidad verificadora asignada y no tenés permiso para agregar anotaciones en su lugar.");
        }
        return actor;
    }

    private static int ResolveCertificationAnnotationFileSize(
        IConfiguration? configuration
    )
    {
        var configuredValue = configuration?["SATAxis:Certification:EvidenceAttachments:MaxFileSizeMb"];
        var configuredMegabytes = int.TryParse(configuredValue, out var parsedMegabytes)
            ? parsedMegabytes
            : DefaultCertificationAnnotationFileSizeMb;
        return Math.Clamp(configuredMegabytes, 1, 500) * 1024 * 1024;
    }

    private async Task<List<CertificationPersonResult>> BuildPersonResultsAsync(
        CertificationCampaignRun run,
        long? campaignCompanyId,
        CancellationToken cancellationToken
    )
    {
        if (_db.Database.IsSqlServer())
            return await BuildPersonResultsSqlAsync(new(run.Id,campaignCompanyId,run.StartedAt),null,cancellationToken);
        var historicalContextAvailable = TryReadPersonContexts(run.ScopeSnapshotJson, out var contexts);
        var itemResults = await _db.CertificationItems.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == run.Id && x.PersonId.HasValue)
            .Select(x => new
            {
                PersonId = x.PersonId!.Value,
                x.AccessComparisonResult,
                x.AccessKind,
                x.AccessEvaluationEvidenceJson
            })
            .ToListAsync(cancellationToken);

        if (!historicalContextAvailable)
        {
            var snapshotScope = CertificationScope.Parse(run.ScopeSnapshotJson);
            var personIds = snapshotScope.PersonIds.Count > 0
                ? snapshotScope.PersonIds
                : itemResults.Select(x => x.PersonId).Distinct().ToHashSet();
            var fallbackScope = snapshotScope with
            {
                PersonIds = personIds,
                IncludeInactive = true
            };
            contexts = personIds.Count == 0
                ? Array.Empty<CertificationPersonContextSnapshot>()
                : await BuildPersonContextSnapshotsAsync(
                    fallbackScope,
                    campaignCompanyId,
                    run.StartedAt,
                    cancellationToken);
        }

        var resultsByPerson = itemResults
            .GroupBy(x => x.PersonId)
            .ToDictionary(
                x => x.Key,
                x => x.Select(y => new CertificationPersonAccessOutcome(
                    y.AccessComparisonResult,
                    CertificationAccessEvaluationEvidenceReader.ReadEvaluationReasonCode(
                        y.AccessEvaluationEvidenceJson), y.AccessKind)).ToArray());
        return CertificationPersonResultProjector.Project(
            contexts,
            resultsByPerson,
            campaignCompanyId,
            historicalContextAvailable);
    }

    private static bool PersonResultContains(
        CertificationPersonResult result,
        string search
    )
    {
        var values = new List<string>
        {
            result.Person.PersonName,
            result.Person.EmployeeNumber
        };
        values.AddRange(result.Person.FormalAssignments.SelectMany(x =>
            new[] { x.PositionCode, x.PositionName }.Concat(x.OrganizationPath.SelectMany(segment => new[] { segment.Code, segment.Name }))));
        values.AddRange(result.Person.LaborRoles.SelectMany(x => new[] { x.Code, x.Name }));
        values.AddRange(result.Person.AgileRoles.SelectMany(x => new[]
        {
            x.AgileRoleCode,
            x.AgileRoleName,
            x.StructureCode,
            x.StructureName,
            x.TribeCode,
            x.TribeName
        }));
        return PersonNameSearch.ContainsEitherOrder(result.Person.PersonName, search)
            || values.Skip(1).Any(value => AccentInsensitiveText.Contains(value, search));
    }

    private static void SoftDelete(
        SATAxis.Domain.Common.BaseEntity entity,
        DateTimeOffset now
    )
    {
        entity.IsDeleted = true;
        entity.DeletedAt = now;
        entity.UpdatedAt = now;
    }

    private async Task<IReadOnlyList<CertificationAccessFact>> BuildFactsAsync(
        CertificationScope scope,
        CertificationEvidencePreparationResult evidence,
        CancellationToken cancellationToken,
        Func<int, int, CancellationToken, Task>? progressCallback = null
    )
    {
        var now = DateTimeOffset.UtcNow;
        var personsQuery = _db.Persons.AsNoTracking().Where(x => scope.IncludeInactive || x.EmploymentStatus == "Active");
        if (scope.PersonIds.Count > 0)
        {
            personsQuery = personsQuery.Where(x => scope.PersonIds.Contains(x.Id));
        }
        else if (scope.AccountIds.Count > 0)
        {
            personsQuery = personsQuery.Where(person => _db.Accounts.Any(account =>
                scope.AccountIds.Contains(account.Id) && account.PersonId == person.Id));
        }
        var persons = await personsQuery.ToListAsync(cancellationToken);
        if (progressCallback is not null)
        {
            await progressCallback(0, persons.Count, cancellationToken);
        }
        var personIds = persons.Select(x => x.Id).ToArray();

        var accountsQuery = _db.Accounts.AsNoTracking().Where(x => scope.IncludeInactive || x.Status == "Active");
        if (scope.AccountIds.Count > 0)
        {
            accountsQuery = accountsQuery.Where(x => scope.AccountIds.Contains(x.Id));
        }
        else if (scope.PersonIds.Count > 0)
        {
            accountsQuery = accountsQuery.Where(x => x.PersonId.HasValue && scope.PersonIds.Contains(x.PersonId.Value));
        }
        if (scope.TechnicalPlatformIds.Count > 0)
        {
            accountsQuery = accountsQuery.Where(x => scope.TechnicalPlatformIds.Contains(x.TechnicalPlatformId));
        }
        var accounts = await accountsQuery.ToListAsync(cancellationToken);
        var accountIdsForApplications = accounts.Select(x => x.Id).ToArray();
        var accountTechnicalConnections = accountIdsForApplications.Length == 0
            ? new List<AccountTechnicalConnection>()
            : await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && accountIdsForApplications.Contains(x.AccountId))
                .ToListAsync(cancellationToken);
        var applicationConnectorAccountRecipientRows = accountIdsForApplications.Length == 0
            ? new List<ApplicationConnectorAccountRecipient>()
            : await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .Include(x => x.AccountTechnicalConnection)
                .Include(x => x.BusinessApplicationConnector)
                .Where(x => !x.IsDeleted
                            && x.Status == "Active"
                            && !x.AccountTechnicalConnection.IsDeleted
                            && !x.BusinessApplicationConnector.IsDeleted
                            && accountIdsForApplications.Contains(x.AccountTechnicalConnection.AccountId))
                .ToListAsync(cancellationToken);
        var recipientApplicationIdsByAccount = applicationConnectorAccountRecipientRows
            .GroupBy(x => x.AccountTechnicalConnection.AccountId)
            .ToDictionary(x => x.Key, x => x.Select(link => link.BusinessApplicationConnector.BusinessApplicationId).ToHashSet());
        var recipientRowsByTarget = applicationConnectorAccountRecipientRows
            .GroupBy(x => (
                x.PersonId,
                x.BusinessApplicationConnector.BusinessApplicationId,
                x.BusinessApplicationConnector.ConnectorId))
            .ToDictionary(x => x.Key, x => x.ToArray());
        var accountIdsByRecipientTarget = applicationConnectorAccountRecipientRows
            .GroupBy(x => (
                x.PersonId,
                x.BusinessApplicationConnector.BusinessApplicationId,
                x.BusinessApplicationConnector.ConnectorId))
            .ToDictionary(
                x => x.Key,
                x => x.Select(link => link.AccountTechnicalConnection.AccountId).ToHashSet());

        var roles = await _db.TechnicalRoles.AsNoTracking().ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().ToDictionaryAsync(x => x.Id, cancellationToken);
        var businessApplications = await _db.BusinessApplications.AsNoTracking()
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var businessApplicationConnectors = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted)
            .ToListAsync(cancellationToken);
        var businessApplicationConnectorByTarget = businessApplicationConnectors
            .GroupBy(x => (x.BusinessApplicationId, x.ConnectorId))
            .ToDictionary(x => x.Key, x => x.OrderBy(row => row.Id).First());
        var catalogConnectorIds = permissions.Values.Select(x => x.ConnectorId)
            .Concat(roles.Values.Select(x => x.ConnectorId).OfType<long>())
            .Distinct()
            .ToArray();
        var connectorPlatformIds = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => catalogConnectorIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, x => (long?)x.TechnicalConnection.TechnicalPlatformId, cancellationToken);
        var positions = await _db.Positions.AsNoTracking().ToDictionaryAsync(x => x.Id, cancellationToken);
        var laborRoles = await _db.LaborRoles.AsNoTracking().OperationallyEffective().ToDictionaryAsync(x => x.Id, cancellationToken);

        var formalAssignments = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(_db, now)
            join pair in _db.OrganizationUnitPositions.AsNoTracking() on assignment.OrganizationUnitPositionId equals pair.Id
            where personIds.Contains(assignment.PersonId)
                  && !pair.IsDeleted
            select new FormalAssignment(assignment.PersonId, assignment.Id, assignment.IsPrimary, pair.Id, pair.OrganizationUnitId, pair.PositionId))
            .ToListAsync(cancellationToken);
        var laborAssignments = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
            .Where(x => personIds.Contains(x.PersonId)
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                        && (!x.ValidTo.HasValue || x.ValidTo >= now))
            .ToListAsync(cancellationToken);

        var positionIds = formalAssignments.Select(x => x.PositionId).Distinct().ToArray();
        var organizationUnitPositionIds = formalAssignments.Select(x => x.OrganizationUnitPositionId).Distinct().ToArray();
        var positionLaborRoles = positionIds.Length == 0
            ? new List<PositionLaborRole>()
            : await _db.PositionLaborRoles.AsNoTracking()
                .Where(x => positionIds.Contains(x.PositionId)
                            && x.Status == "Active")
                .ToListAsync(cancellationToken);
        var contextualLaborRoles = organizationUnitPositionIds.Length == 0
            ? new List<OrganizationUnitPositionLaborRole>()
            : await _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                .Where(x => organizationUnitPositionIds.Contains(x.OrganizationUnitPositionId)
                            && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                            && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                            && (!x.ValidTo.HasValue || x.ValidTo >= now))
                .ToListAsync(cancellationToken);

        var laborRoleIds = laborAssignments.Select(x => x.LaborRoleId)
            .Concat(positionLaborRoles.Select(x => x.LaborRoleId))
            .Concat(contextualLaborRoles.Select(x => x.LaborRoleId))
            .Distinct()
            .ToArray();
        var laborRoleRequirements = laborRoleIds.Length == 0
            ? new List<LaborRoleTechnicalRoleRequirement>()
            : await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking()
                .Where(x => laborRoleIds.Contains(x.LaborRoleId))
                .ToListAsync(cancellationToken);
        var laborPermissionRequirements = laborRoleIds.Length == 0
            ? new List<LaborRoleTechnicalPermissionRequirement>()
            : await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking()
                .Where(x => laborRoleIds.Contains(x.LaborRoleId))
                .ToListAsync(cancellationToken);

        var technicalRolePermissions = await _db.TechnicalRolePermissions.AsNoTracking().ToListAsync(cancellationToken);
        var roleRelations = await _db.TechnicalRoleCompositions.AsNoTracking()
            .ToListAsync(cancellationToken);
        var technicalRoleOperations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToListAsync(cancellationToken);
        var technicalPermissionOperations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToListAsync(cancellationToken);
        var connectorOperationConfigurations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToListAsync(cancellationToken);
        var rolePermissionMap = technicalRolePermissions
            .GroupBy(x => x.TechnicalRoleId)
            .ToDictionary(x => x.Key, x => x.Select(y => y.TechnicalPermissionId).Distinct().ToArray());
        var roleChildrenMap = roleRelations
            .GroupBy(x => x.ReceivingTechnicalRoleId)
            .ToDictionary(x => x.Key, x => x.Select(y => y.ContributingTechnicalRoleId).Distinct().ToArray());
        var roleClosureMap = roles.Keys.ToDictionary(
            technicalRoleId => technicalRoleId,
            technicalRoleId => ExpandRoleClosure(technicalRoleId, roleChildrenMap));

        // La composición técnica depende de la combinación Rol Agile + estructura.
        var agileRoleRows = personIds.Length == 0
            ? new List<Dictionary<string, object?>>()
            : await AgileRawSqlStore.QueryAsync(_db, BuildAgileRoleAssignmentSql(personIds), cancellationToken,
                new Dictionary<string, object?> { ["@effectiveAt"] = now });
        var agileTechnicalRoleRows = await AgileRawSqlStore.QueryAsync(_db,
            "SELECT AgileStructureRoleConfigurationId, TechnicalRoleId FROM sataxis.AgileStructureRoleTechnicalRole;", cancellationToken);
        var agileTechnicalPermissionRows = await AgileRawSqlStore.QueryAsync(_db,
            "SELECT AgileStructureRoleConfigurationId, TechnicalPermissionId FROM sataxis.AgileStructureRoleTechnicalPermission;", cancellationToken);
        var agileRolesByPerson = agileRoleRows
            .Select(row => new AgileRoleMembership(
                Convert.ToInt64(row["PersonId"]),
                Convert.ToInt64(row["AgileStructureRoleConfigurationId"]),
                Convert.ToInt64(row["AgileRoleId"]),
                Convert.ToString(row.GetValueOrDefault("Code")) ?? string.Empty,
                Convert.ToString(row.GetValueOrDefault("Name")) ?? string.Empty,
                Convert.ToString(row.GetValueOrDefault("AssignmentOrigin")) ?? "Agile"))
            .GroupBy(x => x.PersonId)
            .ToDictionary(x => x.Key, x => x.DistinctBy(y => y.AgileStructureRoleConfigurationId).ToArray());
        var agileTechnicalRoles = agileTechnicalRoleRows
            .GroupBy(row => Convert.ToInt64(row["AgileStructureRoleConfigurationId"]))
            .ToDictionary(x => x.Key, x => x.Select(row => Convert.ToInt64(row["TechnicalRoleId"])).Distinct().ToArray());
        var agileTechnicalPermissions = agileTechnicalPermissionRows
            .GroupBy(row => Convert.ToInt64(row["AgileStructureRoleConfigurationId"]))
            .ToDictionary(x => x.Key, x => x.Select(row => Convert.ToInt64(row["TechnicalPermissionId"])).Distinct().ToArray());

        var evidenceRunPublicIds = evidence.Sources
            .Where(CertificationEvidenceSourceEvaluator.IsAvailable)
            .Select(x => x.RunId!.Value)
            .Distinct()
            .ToArray();
        var connectorRuns = await _db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && evidenceRunPublicIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var evidenceRunIds = connectorRuns.Keys.ToArray();
        var connectors = await _db.Connectors.AsNoTracking().ToDictionaryAsync(x => x.Id, cancellationToken);
        // La ausencia sólo vale para la Cuenta y el Conector que realmente se leyeron.
        var connectorByPublicId = connectors.Values.ToDictionary(x => x.PublicId);
        var connectorRunByPublicId = connectorRuns.Values.ToDictionary(x => x.PublicId);
        var completeAccountConnectors = new HashSet<(long AccountId, long ConnectorId)>();
        foreach (var source in evidence.Sources.Where(CertificationEvidenceSourceEvaluator.IsAvailable))
        {
            if (!connectorByPublicId.TryGetValue(source.ConnectorId, out var sourceConnector)
                || !source.RunId.HasValue
                || !connectorRunByPublicId.TryGetValue(source.RunId.Value, out var sourceRun)
                || sourceRun.ConnectorId != sourceConnector.Id)
            {
                continue;
            }
            foreach (var account in accounts.Where(x => x.TechnicalPlatformId == sourceConnector.TechnicalConnection.TechnicalPlatformId
                        && CertificationEvidenceSourceEvaluator.ProvesAbsence(source, x.Id)))
            {
                completeAccountConnectors.Add((account.Id, sourceConnector.Id));
            }
        }
        var detectedTechnicalAccesses = evidenceRunIds.Length == 0
            ? new List<DetectedTechnicalAccess>()
            : await _db.DetectedTechnicalAccesses.AsNoTracking()
                .Where(x => evidenceRunIds.Contains(x.ConnectorRunId))
                .ToListAsync(cancellationToken);
        var detectedAccounts = evidenceRunIds.Length == 0
            ? new List<DetectedAccount>()
            : await _db.DetectedAccounts.AsNoTracking()
                .Where(x => evidenceRunIds.Contains(x.ConnectorRunId))
                .ToListAsync(cancellationToken);
        completeAccountConnectors.RemoveWhere(pair =>
            connectors[pair.ConnectorId].TechnicalConnection.Type is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana
            && !detectedAccounts.Any(observed => observed.AccountId == pair.AccountId
                && connectorRuns[observed.ConnectorRunId].ConnectorId == pair.ConnectorId
                && accountTechnicalConnections.Any(link => link.AccountId == pair.AccountId && link.ConnectorId == pair.ConnectorId
                    && link.ResolutionStatus is (AccountTechnicalConnectionResolutionStatuses.Verified or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
                    && ObservedAccessRevocationAuthority.IdentityMatches(link, observed))));

        var personById = persons.ToDictionary(x => x.Id);
        var accountById = accounts.ToDictionary(x => x.Id);
        var primaryFormalAssignmentByPerson = formalAssignments
            .GroupBy(x => x.PersonId)
            .ToDictionary(
                x => x.Key,
                x => x.FirstOrDefault(y => y.IsPrimary) ?? x.First());
        var effectiveLaborRolesByPerson = new Dictionary<long, HashSet<long>>();
        var facts = new List<CertificationAccessFact>();
        var roleExecutionResolver = new TechnicalRoleExecutionResolver();
        var roleResolutionCache = new Dictionary<long, TechnicalRoleResolution>();

        CertificationRecipientResolutionSnapshot RecipientResolution(
            Person person,
            Account? account,
            long businessApplicationId,
            long connectorId
        )
        {
            businessApplications.TryGetValue(businessApplicationId, out var application);
            connectors.TryGetValue(connectorId, out var connector);
            businessApplicationConnectorByTarget.TryGetValue(
                (businessApplicationId, connectorId),
                out var applicationConnector);
            var recipientRows = recipientRowsByTarget.GetValueOrDefault(
                                    (person.Id, businessApplicationId, connectorId))
                                ?? Array.Empty<ApplicationConnectorAccountRecipient>();
            var candidateCount = recipientRows
                .Select(row => row.AccountTechnicalConnection.AccountId)
                .Distinct()
                .Count();
            var selected = account is null
                ? null
                : recipientRows.FirstOrDefault(row =>
                    row.AccountTechnicalConnection.AccountId == account.Id);
            var status = applicationConnector is null
                ? CertificationRecipientResolutionStatuses.ConfigurationMissing
                : selected is not null && candidateCount == 1
                    ? CertificationRecipientResolutionStatuses.Resolved
                    : candidateCount > 1
                        ? CertificationRecipientResolutionStatuses.Ambiguous
                        : CertificationRecipientResolutionStatuses.Missing;
            var reasonCode = status switch
            {
                CertificationRecipientResolutionStatuses.Resolved => string.Empty,
                CertificationRecipientResolutionStatuses.Ambiguous => CertificationEvaluationReasonCodes.AmbiguousRecipientAccount,
                CertificationRecipientResolutionStatuses.ConfigurationMissing => CertificationEvaluationReasonCodes.MissingApplicationConnector,
                _ => CertificationEvaluationReasonCodes.MissingRecipientAccount
            };
            var accountConnection = selected?.AccountTechnicalConnection;

            return new CertificationRecipientResolutionSnapshot(
                status,
                reasonCode,
                application?.PublicId ?? Guid.Empty,
                application?.Code ?? string.Empty,
                application?.Name ?? string.Empty,
                connector?.PublicId ?? Guid.Empty,
                connector?.Code ?? string.Empty,
                connector?.Name ?? string.Empty,
                candidateCount,
                account?.PublicId,
                account?.Username ?? string.Empty,
                accountConnection?.ResolutionStatus ?? string.Empty,
                accountConnection?.ExternalAccountId ?? string.Empty,
                accountConnection?.ExternalAccountIdType ?? string.Empty,
                accountConnection?.ExternalScope ?? string.Empty,
                BusinessApplicationConnectorInternalId: applicationConnector?.Id
                    ?? selected?.BusinessApplicationConnectorId);
        }

        long? ResolveOrganizationUnit(
            Person? person
        )
        {
            return person is not null
            && primaryFormalAssignmentByPerson.TryGetValue(person.Id, out var assignment)
                ? assignment.OrganizationUnitId
                : null;
        }
        long? ResolvePosition(
            Person? person
        )
        {
            return person is not null
            && primaryFormalAssignmentByPerson.TryGetValue(person.Id, out var assignment)
                ? assignment.PositionId
                : null;
        }
        long? ResolveSingleApplication(
            Account? account
        )
        {
            return account is not null
            && recipientApplicationIdsByAccount.TryGetValue(account.Id, out var applicationIds)
            && applicationIds.Count == 1
                ? applicationIds.First()
                : null;
        }

        TechnicalRoleResolution ResolveRole(
            long technicalRoleId
        )
        {
            if (roleResolutionCache.TryGetValue(technicalRoleId, out var cached))
            {
                return cached;
            }
            var resolved = roleExecutionResolver.Resolve(
                [technicalRoleId],
                TechnicalPermissionOperationTypes.Query,
                roles.Values,
                permissions.Values,
                technicalRolePermissions,
                roleRelations,
                technicalRoleOperations);
            roleResolutionCache.Add(technicalRoleId, resolved);
            return resolved;
        }

        CertificationQueryOperationSnapshot QueryOperationForRole(
            TechnicalRole role
        )
        {
            if (role.ConnectorId is not long connectorId || !connectors.TryGetValue(connectorId, out var connector))
            {
                throw new InvalidOperationException($"El Rol Técnico {role.Code} no tiene un Conector activo para certificar su acceso físico.");
            }
            var roleOperation = technicalRoleOperations.FirstOrDefault(x =>
                x.TechnicalRoleId == role.Id
                && x.OperationType.Equals(TechnicalPermissionOperationTypes.Query, StringComparison.OrdinalIgnoreCase))
                ?? new TechnicalRoleOperation
                {
                    TechnicalRoleId = role.Id,
                    OperationType = TechnicalPermissionOperationTypes.Query,
                    ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited,
                    Status = "Active"
                };
            var connectorOperation = connectorOperationConfigurations.FirstOrDefault(x =>
                x.ConnectorId == connector.Id
                && x.OperationType.Equals(TechnicalPermissionOperationTypes.Query, StringComparison.OrdinalIgnoreCase));
            var effective = ConnectorOperationConfigurationService.Resolve(connector, connectorOperation, roleOperation, role.AccessMechanismId);
            var targetScope = TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode) == TechnicalRoleMaterializationModes.LogicalContainer
                ? TechnicalRoleOperationTargetScopes.ContentsOnly
                : TechnicalRoleOperationTargetScopes.Normalize(roleOperation.TargetScope ?? role.DefaultTargetScope);
            return ToQueryOperationSnapshot(connector, effective, targetScope) with { AccessMechanismId = role.AccessMechanismId,
                Action = role.Action, AccessRight = role.AccessRight, AccessDefinitionFingerprint = AccessImpactService.AccessDefinitionFingerprint(connector, null, role) };
        }

        CertificationQueryOperationSnapshot QueryOperationForPermission(
            TechnicalPermission permission
        )
        {
            if (!connectors.TryGetValue(permission.ConnectorId, out var connector))
            {
                throw new InvalidOperationException($"El Permiso Técnico {permission.Code} no tiene un Conector activo para certificarlo.");
            }
            var permissionOperation = technicalPermissionOperations.FirstOrDefault(x =>
                x.TechnicalPermissionId == permission.Id
                && x.OperationType.Equals(TechnicalPermissionOperationTypes.Query, StringComparison.OrdinalIgnoreCase))
                ?? new TechnicalPermissionOperation
                {
                    TechnicalPermissionId = permission.Id,
                    OperationType = TechnicalPermissionOperationTypes.Query,
                    ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector,
                    Status = "Active"
                };
            var connectorOperation = connectorOperationConfigurations.FirstOrDefault(x =>
                x.ConnectorId == connector.Id
                && x.OperationType.Equals(TechnicalPermissionOperationTypes.Query, StringComparison.OrdinalIgnoreCase));
            var effective = ConnectorOperationConfigurationService.Resolve(connector, connectorOperation, permissionOperation, permission.AccessMechanismId);
            return ToQueryOperationSnapshot(connector, effective, string.Empty) with { AccessMechanismId = permission.AccessMechanismId,
                Action = permission.Action, AccessRight = permission.AccessRight, AccessDefinitionFingerprint = AccessImpactService.AccessDefinitionFingerprint(connector, permission, null) };
        }

        CertificationFulfillmentTargetSnapshot TargetSnapshot(
            string targetKind,
            long targetId
        )
        {
            return targetKind == TechnicalRoleResolvedKinds.TechnicalRole && roles.TryGetValue(targetId, out var targetRole)
                ? new CertificationFulfillmentTargetSnapshot(
                    CertificationAccessKinds.TechnicalRole,
                    targetRole.Id,
                    targetRole.Code,
                    targetRole.Name,
                    QueryOperationForRole(targetRole))
                : targetKind == TechnicalRoleResolvedKinds.TechnicalPermission && permissions.TryGetValue(targetId, out var targetPermission)
                    ? new CertificationFulfillmentTargetSnapshot(
                        CertificationAccessKinds.TechnicalPermission,
                        targetPermission.Id,
                        targetPermission.Code,
                        targetPermission.Name,
                        QueryOperationForPermission(targetPermission))
                    : throw new InvalidOperationException($"El objetivo físico {targetKind} {targetId} no existe o no está activo.");
        }

        IReadOnlyList<IReadOnlyList<CertificationTechnicalRolePathStep>> Paths(
            IReadOnlyList<IReadOnlyList<TechnicalRoleResolutionStep>> source
        )
        {
            return source.Select(path => (IReadOnlyList<CertificationTechnicalRolePathStep>)path.Select(step =>
            {
                var pathRole = roles.GetValueOrDefault(step.TechnicalRoleId);
                return new CertificationTechnicalRolePathStep(
                    step.TechnicalRoleId,
                    pathRole?.Code ?? step.TechnicalRoleId.ToString(),
                    pathRole?.Name ?? $"Rol Técnico {step.TechnicalRoleId}",
                    step.RelationKindToNext);
            }).ToArray()).ToArray();
        }

        IReadOnlyList<CertificationEffectiveCapabilitySnapshot> Capabilities(
            TechnicalRoleResolution resolution,
            TechnicalRoleResolvedTarget target
        )
        {
            return resolution.EffectiveCapabilities
                .Where(x => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                    ? x.TechnicalPermissionId == target.TargetId
                    : x.Paths.Any(path => path.Any(step => step.TechnicalRoleId == target.TargetId)))
                .Where(x => permissions.ContainsKey(x.TechnicalPermissionId))
                .Select(x =>
                {
                    var permission = permissions[x.TechnicalPermissionId];
                    var capabilityPaths = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                        ? x.Paths.Where(path => path.Any(step => step.TechnicalRoleId == target.TargetId)).ToArray()
                        : target.Paths;
                    return new CertificationEffectiveCapabilitySnapshot(
                        permission.Id,
                        permission.Code,
                        permission.Name,
                        permission.Criticality,
                        Paths(capabilityPaths));
                })
                .OrderBy(x => x.Code, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        IReadOnlyList<CertificationTechnicalRoleOperationSnapshot> RoleOperationSnapshots(
            TechnicalRoleResolvedTarget target,
            IReadOnlyList<CertificationEffectiveCapabilitySnapshot> capabilities
        )
        {
            var involvedRoleIds = target.Paths.SelectMany(x => x).Select(x => x.TechnicalRoleId)
                .Concat(capabilities.SelectMany(x => x.Paths).SelectMany(x => x).Select(x => x.TechnicalRoleId))
                .Distinct()
                .OrderBy(x => x)
                .ToArray();
            return involvedRoleIds
                .Where(roles.ContainsKey)
                .Where(roleId => TechnicalRoleMaterializationModes.Normalize(roles[roleId].MaterializationMode)
                    == TechnicalRoleMaterializationModes.PlatformEntitlement)
                .Select(roleId =>
            {
                var role = roles[roleId];
                var query = QueryOperationForRole(role);
                return new CertificationTechnicalRoleOperationSnapshot(
                    role.Id,
                    role.Code,
                    role.Name,
                    TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode),
                    query.TargetScope,
                    query);
            }).ToArray();
        }

        CertificationTechnicalRoleResolutionSnapshot ResolutionSnapshot(
            TechnicalRole rootRole,
            TechnicalRoleResolution resolution,
            TechnicalRoleResolvedTarget target,
            IReadOnlyList<CertificationEffectiveCapabilitySnapshot> capabilities
        )
        {
            return new(
                rootRole.Id,
                rootRole.Code,
                rootRole.Name,
                resolution.OperationType,
                resolution.ResolutionFingerprint,
                target.TargetKind,
                target.TargetId,
                Paths(target.Paths),
                RoleOperationSnapshots(target, capabilities),
                resolution.Warnings);
        }

        CertificationAccessFact EnrichRoleTargetFact(
            CertificationAccessFact fact,
            TechnicalRole rootRole,
            TechnicalRoleResolution resolution,
            TechnicalRoleResolvedTarget target
        )
        {
            var capabilities = Capabilities(resolution, target);
            var criticalities = capabilities.Select(x => x.Criticality).Append(fact.Criticality).ToArray();
            return fact with
            {
                Criticality = criticalities.OrderByDescending(CertificationCriticalityRanker.Rank).First(),
                FulfillmentTarget = TargetSnapshot(target.TargetKind, target.TargetId),
                EffectiveCapabilities = capabilities,
                TechnicalRoleResolutions = [ResolutionSnapshot(rootRole, resolution, target, capabilities)]
            };
        }

        CertificationAccessFact EnrichDirectPermissionFact(
            CertificationAccessFact fact,
            TechnicalPermission permission
        )
        {
            return fact with
            {
                FulfillmentTarget = TargetSnapshot(TechnicalRoleResolvedKinds.TechnicalPermission, permission.Id),
                EffectiveCapabilities =
                [
                    new CertificationEffectiveCapabilitySnapshot(
                        permission.Id,
                        permission.Code,
                        permission.Name,
                        permission.Criticality,
                        Array.Empty<IReadOnlyList<CertificationTechnicalRolePathStep>>())
                ],
                TechnicalRoleResolutions = Array.Empty<CertificationTechnicalRoleResolutionSnapshot>()
            };
        }

        CertificationAccessFact FreezePhysicalTarget(
            CertificationAccessFact fact
        )
        {
            if (fact.FulfillmentTarget is not null)
            {
                return fact;
            }
            if (fact.AccessKind.Equals(CertificationAccessKinds.TechnicalPermission, StringComparison.OrdinalIgnoreCase)
                && fact.AccessId is long permissionId
                && permissions.TryGetValue(permissionId, out var permission))
            {
                return EnrichDirectPermissionFact(fact, permission);
            }

            if (fact.AccessKind.Equals(CertificationAccessKinds.TechnicalRole, StringComparison.OrdinalIgnoreCase)
                && fact.AccessId is long roleId
                && roles.TryGetValue(roleId, out var role))
            {
                var resolution = ResolveRole(role.Id);
                var roleTarget = resolution.Targets.FirstOrDefault(x =>
                    x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole && x.TargetId == role.Id);
                if (roleTarget is not null)
                {
                    return EnrichRoleTargetFact(fact, role, resolution, roleTarget);
                }

                return fact with
                {
                    FulfillmentTarget = new CertificationFulfillmentTargetSnapshot(
                        CertificationAccessKinds.TechnicalRole,
                        role.Id,
                        role.Code,
                        role.Name,
                        QueryOperationForRole(role)),
                    EffectiveCapabilities = Array.Empty<CertificationEffectiveCapabilitySnapshot>(),
                    TechnicalRoleResolutions = Array.Empty<CertificationTechnicalRoleResolutionSnapshot>()
                };
            }

            return fact with
            {
                FulfillmentTarget = new CertificationFulfillmentTargetSnapshot(
                    fact.AccessKind,
                    fact.AccessId,
                    fact.AccessCode,
                    fact.AccessDisplayName,
                    null),
                EffectiveCapabilities = Array.Empty<CertificationEffectiveCapabilitySnapshot>(),
                TechnicalRoleResolutions = Array.Empty<CertificationTechnicalRoleResolutionSnapshot>()
            };
        }

        var processedPeople = 0;
        foreach (var person in persons)
        {
            var calculation = await _effectiveAccess.CalculateAsync(person.Id, now, cancellationToken);
            if (calculation is null)
            {
                processedPeople++;
                if (progressCallback is not null)
                {
                    await progressCallback(processedPeople, persons.Count, cancellationToken);
                }
                continue;
            }
            effectiveLaborRolesByPerson[person.Id] = calculation.Roles
                .SelectMany(x => x.ExpectedOrigins)
                .Where(x => x.LaborRoleId.HasValue)
                .Select(x => x.LaborRoleId!.Value)
                .ToHashSet();

            foreach (var access in calculation.Roles.Where(x => x.Expected))
            {
                if (!roles.TryGetValue(access.AccessId, out var rootRole))
                {
                    continue;
                }
                var directOrigins = access.ExpectedOrigins.Where(x => !x.ParentTechnicalRoleId.HasValue).ToArray();
                if (directOrigins.Length == 0)
                {
                    continue;
                }
                var resolution = ResolveRole(rootRole.Id);
                foreach (var origin in directOrigins)
                {
                    var source = new CertificationAccessSource(
                        origin.SourceType,
                        origin.SourceId,
                        origin.StructureType is null ? origin.SourceType : $"{origin.StructureType}:{origin.StructureId}",
                        origin.SourceName,
                        origin.Reason,
                        CertificationExpectedStates.Required);
                    foreach (var resolvedTarget in resolution.Targets)
                    {
                        var paths = resolvedTarget.Paths
                            .Where(path => AccessExclusionRules.AllowsTargetPath(origin, resolvedTarget, path))
                            .ToArray();
                        if (paths.Length == 0)
                            continue;

                        var target = resolvedTarget with { Paths = paths };
                        if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                            && roles.TryGetValue(target.TargetId, out var targetRole))
                        {
                            var targetApplicationId = targetRole.BusinessApplicationId
                                ?? throw new InvalidOperationException("El destino físico del Rol Técnico requiere Aplicación.");
                            var targetConnectorId = targetRole.ConnectorId
                                ?? throw new InvalidOperationException("El destino físico del Rol Técnico requiere Conector.");
                            var resolvedAccounts = ResolveAccounts(
                                accountById,
                                accountIdsByRecipientTarget,
                                person.Id,
                                targetApplicationId,
                                targetConnectorId);
                            foreach (var account in resolvedAccounts)
                            {
                                var recipientResolution = RecipientResolution(
                                    person,
                                    account,
                                    targetApplicationId,
                                    targetConnectorId);
                                var targetFact = RoleFact(
                                    person,
                                    account,
                                    origin.OrganizationUnitId ?? ResolveOrganizationUnit(person),
                                    origin.PositionId ?? ResolvePosition(person),
                                    origin.LaborRoleId,
                                    targetRole,
                                    connectorPlatformIds.GetValueOrDefault(targetConnectorId),
                                    source with { Reason = $"{source.Reason} El Rol Técnico {rootRole.Code} se certifica mediante el Rol Técnico físico {targetRole.Code}." },
                                    null,
                                    recipientResolution);
                                facts.Add(EnrichRoleTargetFact(targetFact, rootRole, resolution, target));
                            }
                        }
                        else if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                                 && permissions.TryGetValue(target.TargetId, out var targetPermission))
                        {
                            var resolvedAccounts = ResolveAccounts(
                                accountById,
                                accountIdsByRecipientTarget,
                                person.Id,
                                targetPermission.BusinessApplicationId,
                                targetPermission.ConnectorId);
                            foreach (var account in resolvedAccounts)
                            {
                                var recipientResolution = RecipientResolution(
                                    person,
                                    account,
                                    targetPermission.BusinessApplicationId,
                                    targetPermission.ConnectorId);
                                var targetFact = PermissionFact(
                                    person,
                                    account,
                                    origin.OrganizationUnitId ?? ResolveOrganizationUnit(person),
                                    origin.PositionId ?? ResolvePosition(person),
                                    origin.LaborRoleId,
                                    targetPermission,
                                    source with { Reason = $"{source.Reason} El Rol Técnico {rootRole.Code} se certifica mediante el Permiso Técnico físico {targetPermission.Code}." },
                                    null,
                                    connectorPlatformIds.GetValueOrDefault(targetPermission.ConnectorId),
                                    recipientResolution);
                                facts.Add(EnrichRoleTargetFact(targetFact, rootRole, resolution, target));
                            }
                        }
                    }
                }
            }

            foreach (var access in calculation.Permissions.Where(x => x.Expected))
            {
                if (!permissions.TryGetValue(access.AccessId, out var permission))
                {
                    continue;
                }
                foreach (var origin in access.ExpectedOrigins.Where(x => !x.ParentTechnicalRoleId.HasValue))
                {
                    var source = new CertificationAccessSource(
                        origin.SourceType,
                        origin.SourceId,
                        origin.StructureType is null ? origin.SourceType : $"{origin.StructureType}:{origin.StructureId}",
                        origin.SourceName,
                        origin.Reason,
                        CertificationExpectedStates.Required);
                    var resolvedAccounts = ResolveAccounts(
                        accountById,
                        accountIdsByRecipientTarget,
                        person.Id,
                        permission.BusinessApplicationId,
                        permission.ConnectorId);
                    foreach (var account in resolvedAccounts)
                    {
                        var recipientResolution = RecipientResolution(
                            person,
                            account,
                            permission.BusinessApplicationId,
                            permission.ConnectorId);
                        var fact = PermissionFact(
                            person,
                            account,
                            origin.OrganizationUnitId ?? ResolveOrganizationUnit(person),
                            origin.PositionId ?? ResolvePosition(person),
                            origin.LaborRoleId,
                            permission,
                            source,
                            null,
                            connectorPlatformIds.GetValueOrDefault(permission.ConnectorId),
                            recipientResolution);
                        facts.Add(EnrichDirectPermissionFact(fact, permission));
                    }
                }
            }

            processedPeople++;
            if (progressCallback is not null)
            {
                await progressCallback(processedPeople, persons.Count, cancellationToken);
            }
        }

        // El bloque anterior de cálculo formal/Agile queda temporalmente como referencia local,
        // pero no participa: la autoridad única es IEffectiveAccessCalculationService.
        foreach (var person in persons.Where(_ => false))
        {
            var personFormalAssignments = formalAssignments.Where(x => x.PersonId == person.Id).ToList();
            var assignedPositions = personFormalAssignments.Select(x => x.PositionId).ToHashSet();
            var assignedUnitPositions = personFormalAssignments.Select(x => x.OrganizationUnitPositionId).ToHashSet();

            var assignedLaborRoles = laborAssignments.Where(x => x.PersonId == person.Id)
                .Select(x => x.LaborRoleId)
                .ToHashSet();
            foreach (var positionLaborRole in positionLaborRoles.Where(x => assignedPositions.Contains(x.PositionId)))
            {
                assignedLaborRoles.Add(positionLaborRole.LaborRoleId);
            }
            foreach (var contextualLaborRole in contextualLaborRoles.Where(x => assignedUnitPositions.Contains(x.OrganizationUnitPositionId)))
            {
                assignedLaborRoles.Add(contextualLaborRole.LaborRoleId);
            }
            effectiveLaborRolesByPerson[person.Id] = assignedLaborRoles;

            var primaryAssignment = personFormalAssignments.FirstOrDefault(x => x.IsPrimary) ?? personFormalAssignments.FirstOrDefault();
            var primaryPositionId = primaryAssignment?.PositionId;
            var orgUnitId = primaryAssignment?.OrganizationUnitId;

            foreach (var laborRoleId in assignedLaborRoles)
            {
                var laborRole = laborRoles.GetValueOrDefault(laborRoleId);
                var laborRoleName = laborRole?.Name ?? $"Rol laboral {laborRoleId}";
                var laborRoleCode = laborRole?.Code ?? string.Empty;

                foreach (var requirement in laborRoleRequirements.Where(x => x.LaborRoleId == laborRoleId))
                {
                    var source = new CertificationAccessSource(
                        "LaborRole",
                        laborRoleId,
                        laborRoleCode,
                        laborRoleName,
                        $"Acceso requerido por el rol laboral {laborRoleName}.",
                        CertificationExpectedStates.Required);
                    AddExpectedRoleTree(
                        facts,
                        person,
                        accountById,
                        accountIdsByRecipientTarget,
                        orgUnitId,
                        primaryPositionId,
                        laborRoleId,
                        requirement.TechnicalRoleId,
                        source,
                        roles,
                        permissions,
                        connectorPlatformIds,
                        roleClosureMap,
                        rolePermissionMap,
                        RecipientResolution);
                }

                foreach (var requirement in laborPermissionRequirements.Where(x => x.LaborRoleId == laborRoleId))
                {
                    if (!permissions.TryGetValue(requirement.TechnicalPermissionId, out var permission))
                    {
                        continue;
                    }
                    var source = new CertificationAccessSource(
                        "LaborRole",
                        laborRoleId,
                        laborRoleCode,
                        laborRoleName,
                        $"Permiso técnico requerido directamente por el rol laboral {laborRoleName}.",
                        CertificationExpectedStates.Required);
                    foreach (var account in ResolveAccounts(
                                 accountById,
                                 accountIdsByRecipientTarget,
                                 person.Id,
                                 permission.BusinessApplicationId,
                                 permission.ConnectorId))
                    {
                        facts.Add(PermissionFact(
                            person,
                            account,
                            orgUnitId,
                            primaryPositionId,
                            laborRoleId,
                            permission,
                            source,
                            null,
                            connectorPlatformIds.GetValueOrDefault(permission.ConnectorId),
                            RecipientResolution(person, account, permission.BusinessApplicationId, permission.ConnectorId)));
                    }
                }
            }

            if (agileRolesByPerson.TryGetValue(person.Id, out var agileMemberships))
            {
                foreach (var membership in agileMemberships)
                {
                    var source = new CertificationAccessSource(
                        "AgileRole",
                        membership.AgileRoleId,
                        membership.Code,
                        membership.Name,
                        $"Acceso derivado del Rol Agile {membership.Name}. Origen: {membership.AssignmentOrigin}.",
                        CertificationExpectedStates.Required);

                    foreach (var technicalRoleId in agileTechnicalRoles.GetValueOrDefault(membership.AgileStructureRoleConfigurationId) ?? Array.Empty<long>())
                    {
                        AddExpectedRoleTree(
                            facts,
                            person,
                            accountById,
                            accountIdsByRecipientTarget,
                            orgUnitId,
                            primaryPositionId,
                            null,
                            technicalRoleId,
                            source,
                            roles,
                            permissions,
                            connectorPlatformIds,
                            roleClosureMap,
                            rolePermissionMap,
                            RecipientResolution);
                    }

                    foreach (var technicalPermissionId in agileTechnicalPermissions.GetValueOrDefault(membership.AgileStructureRoleConfigurationId) ?? Array.Empty<long>())
                    {
                        if (!permissions.TryGetValue(technicalPermissionId, out var permission))
                        {
                            continue;
                        }
                        foreach (var account in ResolveAccounts(
                                     accountById,
                                     accountIdsByRecipientTarget,
                                     person.Id,
                                     permission.BusinessApplicationId,
                                     permission.ConnectorId))
                        {
                            facts.Add(PermissionFact(
                                person,
                                account,
                                orgUnitId,
                                primaryPositionId,
                                null,
                                permission,
                                source,
                                null,
                                connectorPlatformIds.GetValueOrDefault(permission.ConnectorId),
                                RecipientResolution(person, account, permission.BusinessApplicationId, permission.ConnectorId)));
                        }
                    }
                }
            }
        }

        // Las asignaciones directas registradas en SATAxis forman parte del modelo
        // esperado sólo cuando provienen de una política o aprobación explícita.
        foreach (var assignment in Array.Empty<AccountTechnicalRoleAssignment>())
        {
            if (!accountById.TryGetValue(assignment.AccountId, out var account)
                || !roles.TryGetValue(assignment.TechnicalRoleId, out var role))
            {
                continue;
            }
            personById.TryGetValue(account.PersonId ?? 0, out var person);
            var positionId = ResolvePosition(person);
            var laborRoleId = person is null
                ? null
                : effectiveLaborRolesByPerson.GetValueOrDefault(person.Id)?.FirstOrDefault();
            var source = new CertificationAccessSource(
                "DirectAssignment",
                assignment.Id,
                role.Code,
                role.Name,
                $"Asignación directa aprobada en SATAxis ({assignment.SourceSummary}).");
            if (person is null)
            {
                if (role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement && role.ConnectorId is long connectorId)
                    facts.Add(RoleFact(null, account, null, null, laborRoleId, role, connectorPlatformIds.GetValueOrDefault(connectorId), source, null));
                continue;
            }
            AddExpectedRoleTree(
                facts,
                person,
                accountById,
                accountIdsByRecipientTarget,
                ResolveOrganizationUnit(person),
                positionId,
                laborRoleId,
                role.Id,
                source,
                roles,
                permissions,
                connectorPlatformIds,
                roleClosureMap,
                rolePermissionMap,
                RecipientResolution);
        }

        foreach (var assignment in Array.Empty<AccountTechnicalPermissionAssignment>())
        {
            if (!accountById.TryGetValue(assignment.AccountId, out var account)
                || !permissions.TryGetValue(assignment.TechnicalPermissionId, out var permission))
            {
                continue;
            }
            personById.TryGetValue(account.PersonId ?? 0, out var person);
            var source = new CertificationAccessSource(
                "DirectAssignment",
                assignment.Id,
                permission.Code,
                permission.Name,
                $"Permiso directo aprobado en SATAxis ({assignment.SourceSummary}).");
            facts.Add(PermissionFact(
                person,
                account,
                ResolveOrganizationUnit(person),
                ResolvePosition(person),
                person is null ? null : effectiveLaborRolesByPerson.GetValueOrDefault(person.Id)?.FirstOrDefault(),
                permission,
                source,
                null));
        }

        var sapCompositeInformation = SapRoleObservedAccess.CompositeInformation(detectedTechnicalAccesses);
        foreach (var observed in detectedTechnicalAccesses)
        {
            accountById.TryGetValue(observed.AccountId ?? 0, out var account);
            personById.TryGetValue(observed.PersonId ?? account?.PersonId ?? 0, out var person);
            roles.TryGetValue(observed.TechnicalRoleId ?? 0, out var role);
            permissions.TryGetValue(observed.TechnicalPermissionId ?? 0, out var permission);
            if (role is null && permission is null)
            {
                continue;
            }

            var run = connectorRuns.GetValueOrDefault(observed.ConnectorRunId);
            var connector = run is null ? null : connectors.GetValueOrDefault(run.ConnectorId);
            var observedAccount = detectedAccounts.FirstOrDefault(x => x.ConnectorRunId == observed.ConnectorRunId
                && x.AccountId == observed.AccountId && x.PersonId == observed.PersonId);
            var syntheticTestObservation = observedAccount is not null && connector is not null
                && connector.TechnicalConnection.Type == TechnicalConnectionTypes.TestData
                && account?.Source == "TestPlatformObserved";
            var observedIdentityVerified = syntheticTestObservation
                || observedAccount is not null && connector is not null
                    && accountTechnicalConnections.Any(x => x.AccountId == observed.AccountId
                        && x.ConnectorId == connector.Id
                        && x.ResolutionStatus is (AccountTechnicalConnectionResolutionStatuses.Verified
                            or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
                        && ObservedAccessRevocationAuthority.IdentityMatches(x, observedAccount));
            var inheritedOnly = SapRoleObservedAccess.IsInheritedOnly(observed.Source);
            var inheritedInformation = inheritedOnly ? SapRoleObservedAccess.Describe(observed)
                : sapCompositeInformation.GetValueOrDefault((observed.ConnectorRunId, observed.AccountId, observed.ExternalTechnicalAccessId), "");
            var observedSource = inheritedOnly ? null : new CertificationObservedSource(
                "PlatformConnector",
                connector?.Id,
                observed.ConnectorRunId,
                observed.ExternalTechnicalAccessId.Length > 0 ? observed.ExternalTechnicalAccessId : observed.TechnicalAccessCode,
                SapRoleObservedAccess.IsIndirect(observed.Source)
                    ? $"{connector?.Name ?? observed.Source}. {SapRoleObservedAccess.Describe(observed)}"
                    : connector?.Name ?? observed.Source,
                run?.FinishedAt ?? run?.StartedAt,
                $"normalized-access:{observed.Id}");
            var organizationUnitId = ResolveOrganizationUnit(person);
            var positionId = ResolvePosition(person);
            var laborRoleId = person is null
                ? null
                : effectiveLaborRolesByPerson.GetValueOrDefault(person.Id)?.FirstOrDefault();

            if (role is not null)
            {
                facts.Add(RoleFact(
                    person,
                    account,
                    organizationUnitId,
                    positionId,
                    laborRoleId,
                    role,
                    connector?.TechnicalConnection.TechnicalPlatformId ?? account?.TechnicalPlatformId,
                    null,
                    observedSource,
                    person is null ? null : RecipientResolution(person, account,
                        role.BusinessApplicationId ?? throw new InvalidOperationException("El Rol Técnico observado requiere Aplicación."),
                        role.ConnectorId ?? throw new InvalidOperationException("El Rol Técnico observado requiere Conector.")))
                    with { ObservedIdentityVerified = observedIdentityVerified, EvidenceInformation = inheritedInformation });
                continue;
            }

            facts.Add(PermissionFact(
                person,
                account,
                organizationUnitId,
                positionId,
                laborRoleId,
                permission!,
                null,
                observedSource,
                connectorPlatformIds.GetValueOrDefault(permission!.ConnectorId),
                person is null ? null : RecipientResolution(person, account, permission.BusinessApplicationId, permission.ConnectorId))
                with { ObservedIdentityVerified = observedIdentityVerified, EvidenceInformation = inheritedInformation });
        }
        // Una identidad externa sin Cuenta catalogada es inventario, no una Cuenta
        // huérfana gobernada. Su atribución sólo viene de la política de descubrimiento.
        foreach (var observedAccount in detectedAccounts.Where(x => x.AccountId.HasValue && !x.PersonId.HasValue))
        {
            accountById.TryGetValue(observedAccount.AccountId ?? 0, out var account);
            var run = connectorRuns.GetValueOrDefault(observedAccount.ConnectorRunId);
            var connector = run is null ? null : connectors.GetValueOrDefault(run.ConnectorId);
            facts.Add(new CertificationAccessFact(
                null,
                account?.Id ?? observedAccount.AccountId,
                null,
                null,
                null,
                run?.TechnicalPlatformId,
                ResolveSingleApplication(account),
                CertificationAccessKinds.PlatformAccount,
                null,
                "ORPHAN_ACCOUNT",
                observedAccount.Username,
                "Critical",
                true,
                Array.Empty<CertificationAccessSource>(),
                new[]
                {
                    new CertificationObservedSource(
                        "PlatformAccount",
                        connector?.Id,
                        observedAccount.ConnectorRunId,
                        observedAccount.ExternalId,
                        connector?.Name ?? "Plataforma",
                        run?.FinishedAt ?? run?.StartedAt,
                        $"normalized-account:{observedAccount.Id}")
                }));
        }

        return facts.Select(FreezePhysicalTarget).Select(fact =>
        {
            long? connectorId = fact.AccessKind == CertificationAccessKinds.TechnicalRole && fact.AccessId is long roleId
                && roles.TryGetValue(roleId, out var role) ? role.ConnectorId
                : fact.AccessKind == CertificationAccessKinds.TechnicalPermission && fact.AccessId is long permissionId
                    && permissions.TryGetValue(permissionId, out var permission) ? permission.ConnectorId : null;
            var available = CertificationEvidenceCoverage.IsAvailable(fact, connectorId, completeAccountConnectors);
            var connector = connectorId.HasValue ? connectors.GetValueOrDefault(connectorId.Value) : null;
            if (connector?.TechnicalConnection.Type is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana
                && !fact.ObservedIdentityVerified) available = false;
            var source = connector is null ? null : evidence.Sources.FirstOrDefault(item => item.ConnectorId == connector.PublicId);
            var accountName = fact.AccountId.HasValue
                ? accountById.GetValueOrDefault(fact.AccountId.Value)?.Username ?? "Cuenta no identificada"
                : "Cuenta no resuelta";
            var failure = available || connector is null || !fact.AccountId.HasValue
                ? string.Empty
                : source is null
                    ? $"No se registró una captura del Conector {connector.Name} para la Cuenta {accountName}."
                    : CertificationEvidenceSourceEvaluator.IsAvailable(source)
                        ? $"La captura del Conector {connector.Name} no acreditó la ausencia de accesos para la Cuenta {accountName}."
                        : $"La captura del Conector {connector.Name} no aportó evidencia utilizable para la Cuenta {accountName}. "
                          + (string.IsNullOrWhiteSpace(source.Message) ? "Revise el resultado de la captura." : source.Message.Trim());
            var confirmedAbsent = source is not null
                && CertificationEvidenceSourceEvaluator.ConfirmsExternalAccountAbsence(source, fact);
            return CertificationExternalAccountIdentification.Classify(
                fact with { EvidenceAvailable = available || confirmedAbsent, EvidenceFailureExplanation = failure,
                    ExternalAccountAbsenceConfirmed = confirmedAbsent }, source);
        }).ToList();
    }

    private static string BuildAgileRoleAssignmentSql(
        IEnumerable<long> personIds
    )
    {
        var safePersonIds = string.Join(",", personIds.Distinct().OrderBy(x => x));
        if (safePersonIds.Length == 0)
        {
            return "SELECT CAST(NULL AS BIGINT) PersonId, CAST(NULL AS BIGINT) AgileStructureRoleConfigurationId, CAST(NULL AS BIGINT) AgileRoleId, CAST(N'' AS NVARCHAR(128)) Code, CAST(N'' AS NVARCHAR(256)) Name, CAST(N'' AS NVARCHAR(64)) AssignmentOrigin WHERE 1=0;";
        }
        return $"""
SELECT DISTINCT a.PersonId, acr.Id AS AgileStructureRoleConfigurationId, agileRole.Id AS AgileRoleId,
    agileRole.Code, agileRole.Name, CONCAT(N'Asignación ',a.StructureType) AS AssignmentOrigin
FROM sataxis.PersonAgileRoleAssignment a
{AgileEffectiveAssignmentQuery.ContextJoin}
WHERE a.IsDeleted=0 AND a.PersonId IN ({safePersonIds})
{AgileEffectiveAssignmentQuery.CurrentPredicate};
""";
    }

    private static long[] ExpandRoleClosure(
        long rootRoleId,
        IReadOnlyDictionary<long, long[]> childrenByRole
    )
    {
        var visited = new HashSet<long>();
        var pending = new Stack<long>();
        pending.Push(rootRoleId);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current))
            {
                continue;
            }
            if (!childrenByRole.TryGetValue(current, out var children))
            {
                continue;
            }
            foreach (var child in children)
            {
                pending.Push(child);
            }
        }
        return visited.ToArray();
    }

    private sealed record AgileRoleMembership(
        long PersonId,
        long AgileStructureRoleConfigurationId,
        long AgileRoleId,
        string Code,
        string Name,
        string AssignmentOrigin
    );
    private sealed record FormalAssignment(
        long PersonId,
        long AssignmentId,
        bool IsPrimary,
        long OrganizationUnitPositionId,
        long OrganizationUnitId,
        long PositionId
    );

    private static CertificationAccessSource RequirementSource(
        string type,
        long sourceId,
        string sourceCode,
        string sourceName,
        bool isForbidden,
        string origin
    )
    {
        return new(type, sourceId, sourceCode, sourceName, $"Regla de acceso {origin}.", isForbidden ? CertificationExpectedStates.Forbidden : CertificationExpectedStates.Required);
    }

    private static CertificationQueryOperationSnapshot ToQueryOperationSnapshot(
        Connector connector,
        ConnectorOperationConfigurationModel effective,
        string targetScope
    )
    {
        return new(
            TechnicalPermissionOperationTypes.Query,
            connector.Id,
            connector.Code,
            connector.Name,
            effective.ExecutionMode,
            effective.Source,
            targetScope,
            effective.TimeoutSeconds,
            effective.MaxRetries,
            effective.IdempotencyMode,
            Sha256Hasher.ComputeLowerHex(effective.CommandTemplate ?? string.Empty));
    }

    private async Task<CertificationExecutionScope> FreezeExecutionScopeAsync(
        CertificationExecutionScope executionScope,
        long? campaignCompanyId,
        DateTimeOffset capturedAt,
        CancellationToken cancellationToken
    )
    {
        if (TryReadPersonContexts(executionScope.SnapshotJson, out _))
        {
            // Reanudaciones y reintentos conservan la fotografía original.
            return executionScope;
        }

        var contexts = executionScope.ResolvedFromDimensions
            && executionScope.EvaluationScope.PersonIds.Count == 0
            && executionScope.EvaluationScope.AccountIds.Count == 0
            ? Array.Empty<CertificationPersonContextSnapshot>()
            : await BuildPersonContextSnapshotsAsync(
            executionScope.EvaluationScope,
            campaignCompanyId,
            capturedAt,
            cancellationToken);
        var personIds = contexts.Select(context => context.PersonId).ToHashSet();
        var explicitAccounts = ExplicitAccountScope(executionScope.SnapshotJson);
        var allowUnowned = explicitAccounts || !executionScope.ResolvedFromDimensions
            && executionScope.EvaluationScope.PersonIds.Count == 0;
        var evaluationAccounts = await FreezeAccountIdsAsync(executionScope.EvaluationScope,
            personIds, executionScope.ResolvedFromDimensions, allowUnowned, cancellationToken);
        var evidenceAccounts = explicitAccounts ? evaluationAccounts.ToHashSet()
            : await FreezeAccountIdsAsync(executionScope.EvidenceScope,
                personIds, executionScope.ResolvedFromDimensions, allowUnowned, cancellationToken);
        var evaluation = executionScope.EvaluationScope with { PersonIds = personIds, AccountIds = evaluationAccounts };
        var connectorAccounts = executionScope.EvidenceScope.AccountIdsByConnector?.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlySet<long>)pair.Value.Where(evidenceAccounts.Contains).ToHashSet());
        var evidence = executionScope.EvidenceScope with
        {
            PersonIds = personIds, AccountIds = evidenceAccounts, AccountIdsByConnector = connectorAccounts
        };
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(executionScope.SnapshotJson) ? "{}" : executionScope.SnapshotJson);
        var properties = document.RootElement.ValueKind == JsonValueKind.Object
            ? document.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone(), StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        properties["personContextsCapturedAt"] = JsonSerializer.SerializeToElement(capturedAt);
        properties["personContexts"] = JsonSerializer.SerializeToElement(contexts);
        properties["accountSelectionExplicit"] = JsonSerializer.SerializeToElement(explicitAccounts);
        properties["personIds"] = JsonSerializer.SerializeToElement(personIds.Order());
        properties["accountIds"] = JsonSerializer.SerializeToElement(evaluationAccounts.Order());
        // Persistir los IDs ya resueltos también en los alcances legacy: al
        // reanudar no se reinterpretan GUIDs de entrada como IDs internos.
        properties["technicalPlatformIds"] = JsonSerializer.SerializeToElement(evaluation.TechnicalPlatformIds.Order());
        properties["businessApplicationIds"] = JsonSerializer.SerializeToElement(evaluation.BusinessApplicationIds.Order());
        properties["roleIds"] = JsonSerializer.SerializeToElement(evaluation.RoleIds.Order());
        properties["permissionIds"] = JsonSerializer.SerializeToElement(evaluation.PermissionIds.Order());
        properties["organizationUnitIds"] = JsonSerializer.SerializeToElement(evaluation.OrganizationUnitIds.Order());
        properties["positionIds"] = JsonSerializer.SerializeToElement(evaluation.PositionIds.Order());
        properties["laborRoleIds"] = JsonSerializer.SerializeToElement(evaluation.LaborRoleIds.Order());
        properties["evidenceAccountIds"] = JsonSerializer.SerializeToElement(evidenceAccounts.Order());
        properties["evidenceTechnicalPlatformIds"] = JsonSerializer.SerializeToElement(evidence.TechnicalPlatformIds.Order());
        properties["evidenceBusinessApplicationIds"] = JsonSerializer.SerializeToElement(evidence.BusinessApplicationIds.Order());
        if (connectorAccounts is not null)
            properties["evidenceAccountIdsByConnector"] = JsonSerializer.SerializeToElement(connectorAccounts);
        properties["summary"] = JsonSerializer.SerializeToElement(
            $"Alcance congelado · {PeopleLabel(personIds.Count)} · {evaluationAccounts.Count} Cuentas");
        return executionScope with
        {
            EvaluationScope = evaluation, EvidenceScope = evidence, SnapshotJson = JsonSerializer.Serialize(properties)
        };
    }

    private async Task<HashSet<long>> FreezeAccountIdsAsync(CertificationScope scope,
        IReadOnlySet<long> personIds, bool resolvedFromDimensions, bool allowUnowned, CancellationToken ct)
    {
        var accounts = _db.Accounts.AsNoTracking()
            .Where(account => scope.IncludeInactive || account.Status == "Active");
        if (resolvedFromDimensions || scope.AccountIds.Count > 0)
            accounts = accounts.Where(account => scope.AccountIds.Contains(account.Id));
        if (scope.TechnicalPlatformIds.Count > 0)
            accounts = accounts.Where(account => scope.TechnicalPlatformIds.Contains(account.TechnicalPlatformId));
        return (await accounts.Where(account => account.PersonId.HasValue
                ? personIds.Contains(account.PersonId.Value) : allowUnowned)
            .Select(account => account.Id).ToArrayAsync(ct)).ToHashSet();
    }

    private async Task<IReadOnlyList<CertificationPersonContextSnapshot>> BuildPersonContextSnapshotsAsync(
        CertificationScope scope,
        long? campaignCompanyId,
        DateTimeOffset capturedAt,
        CancellationToken cancellationToken
    )
    {
        var personsQuery = _db.Persons.AsNoTracking()
            .Where(x => scope.IncludeInactive || x.EmploymentStatus == "Active");
        if (campaignCompanyId.HasValue)
        {
            personsQuery = personsQuery.Where(x => x.CompanyId == campaignCompanyId.Value);
        }
        if (scope.PersonIds.Count > 0)
        {
            personsQuery = personsQuery.Where(x => scope.PersonIds.Contains(x.Id));
        }
        else if (scope.AccountIds.Count > 0)
        {
            personsQuery = personsQuery.Where(person => _db.Accounts.Any(account =>
                scope.AccountIds.Contains(account.Id) && account.PersonId == person.Id));
        }
        var persons = await personsQuery
            .OrderBy(x => x.LastName)
            .ThenBy(x => x.FirstName)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var personIds = persons.Select(x => x.Id).ToArray();
        if (personIds.Length == 0)
        {
            return Array.Empty<CertificationPersonContextSnapshot>();
        }

        var formalRows = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(_db, capturedAt)
            join unitPosition in _db.OrganizationUnitPositions.AsNoTracking()
                on assignment.OrganizationUnitPositionId equals unitPosition.Id
            join position in _db.Positions.AsNoTracking()
                on unitPosition.PositionId equals position.Id
            join organizationUnit in _db.OrganizationUnits.AsNoTracking()
                on unitPosition.OrganizationUnitId equals organizationUnit.Id
            where personIds.Contains(assignment.PersonId) && !unitPosition.IsDeleted
            select new FormalPersonContextRow(
                assignment.Id,
                assignment.PersonId,
                assignment.IsPrimary,
                unitPosition.Id,
                position.Id,
                position.Code,
                position.Name,
                organizationUnit.Id,
                organizationUnit.Name))
            .ToListAsync(cancellationToken);
        var organizationUnits = await _db.OrganizationUnits.AsNoTracking()
            .Select(x => new OrganizationUnitContextRow(x.Id, x.ParentOrganizationUnitId, x.Code, x.Name))
            .ToListAsync(cancellationToken);
        var organizationUnitById = organizationUnits.ToDictionary(x => x.Id);

        var positionIds = formalRows.Select(x => x.PositionId).Distinct().ToArray();
        var unitPositionIds = formalRows.Select(x => x.OrganizationUnitPositionId).Distinct().ToArray();
        var positionRoleLinks = positionIds.Length == 0
            ? new List<PositionLaborRole>()
            : await _db.PositionLaborRoles.AsNoTracking()
                .Where(x => positionIds.Contains(x.PositionId)
                            && x.Status == "Active")
                .ToListAsync(cancellationToken);
        var contextualRoleLinks = unitPositionIds.Length == 0
            ? new List<OrganizationUnitPositionLaborRole>()
            : await _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                .Where(x => unitPositionIds.Contains(x.OrganizationUnitPositionId)
                            && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                            && (!x.ValidFrom.HasValue || x.ValidFrom <= capturedAt)
                            && (!x.ValidTo.HasValue || x.ValidTo >= capturedAt))
                .ToListAsync(cancellationToken);
        var formalAssignmentIds = formalRows.Select(x => x.AssignmentId).ToArray();
        var additionalRoleLinks = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
            .Where(x => personIds.Contains(x.PersonId)
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= capturedAt)
                        && (!x.ValidTo.HasValue || x.ValidTo >= capturedAt)
                        && (!x.PersonOrganizationalAssignmentId.HasValue
                            || formalAssignmentIds.Contains(x.PersonOrganizationalAssignmentId.Value)))
            .ToListAsync(cancellationToken);
        var laborRoleIds = positionRoleLinks.Select(x => x.LaborRoleId)
            .Concat(contextualRoleLinks.Select(x => x.LaborRoleId))
            .Concat(additionalRoleLinks.Select(x => x.LaborRoleId))
            .Distinct()
            .ToArray();
        var laborRoles = laborRoleIds.Length == 0
            ? new Dictionary<long, LaborRole>()
            : await _db.LaborRoles.AsNoTracking().OperationallyEffective()
                .Where(x => laborRoleIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

        var origins = new Dictionary<(long PersonId, long LaborRoleId), List<CertificationLaborRoleOrigin>>();
        void AddOrigin(
            long personId,
            long laborRoleId,
            CertificationLaborRoleOrigin origin
        )
        {
            var key = (personId, laborRoleId);
            if (!origins.TryGetValue(key, out var values))
            {
                values = new List<CertificationLaborRoleOrigin>();
                origins[key] = values;
            }
            if (!values.Any(x => x.Type == origin.Type && x.SourceId == origin.SourceId))
            {
                values.Add(origin);
            }
        }

        var positionRolesByPosition = positionRoleLinks.ToLookup(x => x.PositionId);
        var contextualRolesByPair = contextualRoleLinks.ToLookup(x => x.OrganizationUnitPositionId);
        var formalByAssignment = formalRows.ToDictionary(x => x.AssignmentId);
        foreach (var formal in formalRows)
        {
            foreach (var link in positionRolesByPosition[formal.PositionId])
            {
                AddOrigin(formal.PersonId, link.LaborRoleId, new CertificationLaborRoleOrigin(
                    CertificationLaborRoleOriginTypes.Position,
                    formal.PositionId,
                    formal.PositionName));
            }
            foreach (var link in contextualRolesByPair[formal.OrganizationUnitPositionId])
            {
                AddOrigin(formal.PersonId, link.LaborRoleId, new CertificationLaborRoleOrigin(
                    CertificationLaborRoleOriginTypes.OrganizationalContext,
                    formal.OrganizationUnitPositionId,
                    $"{formal.OrganizationUnitName} / {formal.PositionName}"));
            }
        }
        foreach (var link in additionalRoleLinks)
        {
            var sourceName = !string.IsNullOrWhiteSpace(link.AssignmentReason)
                ? link.AssignmentReason
                : link.PersonOrganizationalAssignmentId.HasValue
                    && formalByAssignment.TryGetValue(link.PersonOrganizationalAssignmentId.Value, out var formal)
                        ? $"{formal.OrganizationUnitName} / {formal.PositionName}"
                        : "Asignación adicional";
            AddOrigin(link.PersonId, link.LaborRoleId, new CertificationLaborRoleOrigin(
                CertificationLaborRoleOriginTypes.Additional,
                link.Id,
                sourceName));
        }

        var agileAssignments = await AgileEffectiveAssignmentQuery.At(_db, capturedAt)
            .Where(x => personIds.Contains(x.PersonId))
            .ToListAsync(cancellationToken);
        var agileByPerson = agileAssignments
            .Select(ToAgileRoleContext)
            .Where(x => x is not null)
            .Select(x => x!)
            .GroupBy(x => x.PersonId)
            .ToDictionary(
                x => x.Key,
                x => x.Select(y => y.Context).OrderBy(y => y.StructureType).ThenBy(y => y.StructureName).ToList());
        var formalByPerson = formalRows.GroupBy(x => x.PersonId).ToDictionary(x => x.Key, x => x.ToList());

        return persons.Select(person =>
        {
            var formalAssignments = formalByPerson.GetValueOrDefault(person.Id) ?? new List<FormalPersonContextRow>();
            var formalContexts = formalAssignments
                .OrderByDescending(x => x.IsPrimary)
                .ThenBy(x => x.PositionName)
                .Select(x => new CertificationFormalAssignmentContext(
                    x.AssignmentId,
                    x.IsPrimary,
                    x.PositionId,
                    x.PositionCode,
                    x.PositionName,
                    BuildOrganizationPath(x.OrganizationUnitId, organizationUnitById)))
                .ToList();
            var laborRoleContexts = origins
                .Where(x => x.Key.PersonId == person.Id && laborRoles.ContainsKey(x.Key.LaborRoleId))
                .Select(x => new CertificationLaborRoleContext(
                    x.Key.LaborRoleId,
                    laborRoles[x.Key.LaborRoleId].Code,
                    laborRoles[x.Key.LaborRoleId].Name,
                    x.Value.OrderBy(origin => origin.Type).ThenBy(origin => origin.SourceName).ToList()))
                .OrderBy(x => x.Name)
                .ToList();
            return new CertificationPersonContextSnapshot(
                person.Id,
                person.PublicId,
                person.CompanyId,
                person.FullName,
                person.EmployeeNumber,
                capturedAt,
                formalContexts,
                laborRoleContexts,
                agileByPerson.GetValueOrDefault(person.Id) ?? new List<CertificationAgileRoleContext>());
        }).ToList();
    }

    private static IReadOnlyList<CertificationOrganizationUnitSegment> BuildOrganizationPath(
        long organizationUnitId,
        IReadOnlyDictionary<long, OrganizationUnitContextRow> organizationUnits
    )
    {
        var result = new List<CertificationOrganizationUnitSegment>();
        var visited = new HashSet<long>();
        long? currentId = organizationUnitId;
        while (currentId.HasValue
               && visited.Add(currentId.Value)
               && organizationUnits.TryGetValue(currentId.Value, out var current))
        {
            result.Insert(0, new CertificationOrganizationUnitSegment(current.Id, current.Code, current.Name));
            currentId = current.ParentOrganizationUnitId;
        }
        return result;
    }

    private static AgilePersonContext? ToAgileRoleContext(
        PersonAgileRoleAssignment assignment
    )
    {
        (long Id, string Code, string Name)? structure = assignment.StructureType.Trim().ToLowerInvariant() switch
        {
            "tribe" when assignment.TribeId.HasValue => (assignment.TribeId.Value, assignment.TribeCode ?? string.Empty, assignment.TribeName ?? string.Empty),
            "squad" when assignment.SquadId.HasValue => (assignment.SquadId.Value, assignment.SquadCode ?? string.Empty, assignment.SquadName ?? string.Empty),
            "chapter" when assignment.ChapterId.HasValue => (assignment.ChapterId.Value, assignment.ChapterCode ?? string.Empty, assignment.ChapterName ?? string.Empty),
            "guild" when assignment.GuildId.HasValue => (assignment.GuildId.Value, assignment.GuildCode ?? string.Empty, assignment.GuildName ?? string.Empty),
            _ => null
        };
        if (!structure.HasValue)
        {
            return null;
        }
        return new AgilePersonContext(
            assignment.PersonId,
            new CertificationAgileRoleContext(
                assignment.Id,
                assignment.AgileRoleId,
                assignment.AgileRoleCode ?? string.Empty,
                assignment.AgileRoleName ?? string.Empty,
                assignment.StructureType,
                structure.Value.Id,
                structure.Value.Code,
                structure.Value.Name,
                assignment.TribeId,
                assignment.TribeCode ?? string.Empty,
                assignment.TribeName ?? string.Empty));
    }

    private static bool TryReadPersonContexts(
        string? snapshotJson,
        out IReadOnlyList<CertificationPersonContextSnapshot> contexts
    )
    {
        contexts = Array.Empty<CertificationPersonContextSnapshot>();
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return false;
        }
        try
        {
            using var document = JsonDocument.Parse(snapshotJson);
            var property = document.RootElement.EnumerateObject()
                .FirstOrDefault(x => string.Equals(x.Name, "personContexts", StringComparison.OrdinalIgnoreCase));
            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                return false;
            }
            contexts = JsonSerializer.Deserialize<List<CertificationPersonContextSnapshot>>(
                property.Value.GetRawText(),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<CertificationPersonContextSnapshot>();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<IReadOnlyList<CertificationExecutionConnectorResource>> ResolveExecutionConnectorResourcesAsync(
        CertificationExecutionScope executionScope,
        CancellationToken cancellationToken
    )
    {
        if (executionScope.ResolvedFromDimensions
            && executionScope.EvidenceScope.TechnicalPlatformIds.Count == 0
            && executionScope.EvidenceScope.BusinessApplicationIds.Count == 0)
        {
            return Array.Empty<CertificationExecutionConnectorResource>();
        }

        var scope = executionScope.EvidenceScope;
        var applicationsQuery = _db.BusinessApplications.AsNoTracking().Where(x => x.Status == "Active");
        if (scope.BusinessApplicationIds.Count > 0)
        {
            applicationsQuery = applicationsQuery.Where(x => scope.BusinessApplicationIds.Contains(x.Id));
        }
        if (scope.TechnicalPlatformIds.Count > 0)
        {
            applicationsQuery = applicationsQuery.Where(application =>
                ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()).Any(applicationPlatform =>
                    applicationPlatform.BusinessApplicationId == application.Id
                    && scope.TechnicalPlatformIds.Contains(applicationPlatform.TechnicalPlatformId)));
        }

        var applicationIds = await applicationsQuery.Select(x => x.Id).ToListAsync(cancellationToken);
        var technicalPlatformIds = (await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
            .Where(x => applicationIds.Contains(x.BusinessApplicationId))
            .Select(x => x.TechnicalPlatformId)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();
        technicalPlatformIds.UnionWith(scope.TechnicalPlatformIds);
        var explicitConnectorIds = applicationIds.Count == 0
            ? new HashSet<long>()
            : (await _db.BusinessApplicationConnectors.AsNoTracking()
                .Where(x => applicationIds.Contains(x.BusinessApplicationId))
                .Select(x => x.ConnectorId)
                .Distinct()
                .ToListAsync(cancellationToken)).ToHashSet();

        var connectorsQuery = _db.Connectors.AsNoTracking()
            .Where(x => x.Status == "Active"
                        && (explicitConnectorIds.Contains(x.Id)
                            || (scope.BusinessApplicationIds.Count == 0 && technicalPlatformIds.Contains(x.TechnicalConnection.TechnicalPlatformId)))
                        && (scope.TechnicalPlatformIds.Count == 0 || scope.TechnicalPlatformIds.Contains(x.TechnicalConnection.TechnicalPlatformId)));
        if (executionScope.EvidenceConnectorIds is not null)
        {
            connectorsQuery = connectorsQuery.Where(x => executionScope.EvidenceConnectorIds.Contains(x.PublicId));
        }

        return await connectorsQuery
            .OrderBy(x => x.Code)
            .Select(x => new CertificationExecutionConnectorResource(x.Id, x.PublicId, x.Code, x.Name))
            .ToListAsync(cancellationToken);
    }

    private async Task<CertificationExecutionScope> ResolveExecutionScopeAsync(
        string? scopeJson,
        CancellationToken cancellationToken,
        bool persistedSnapshot = false
    )
    {
        var parsed = CertificationScope.Parse(scopeJson);
        if (string.IsNullOrWhiteSpace(scopeJson) || scopeJson.Trim() == "{}")
        {
            return new CertificationExecutionScope(parsed, parsed, scopeJson ?? "{}", false);
        }

        using var document = JsonDocument.Parse(scopeJson);
        var root = document.RootElement;
        var contractProperty = root.EnumerateObject()
            .FirstOrDefault(x => string.Equals(x.Name, "scopeResolutionContract", StringComparison.OrdinalIgnoreCase));
        if (contractProperty.Value.ValueKind == JsonValueKind.String
            && (string.Equals(contractProperty.Value.GetString(), "Dimensions", StringComparison.Ordinal)
                || string.Equals(contractProperty.Value.GetString(), "AccountDiscovery", StringComparison.Ordinal)
                || string.Equals(contractProperty.Value.GetString(), "OriginScope", StringComparison.Ordinal)))
        {
            var evidenceConnectorIdsProperty = root.EnumerateObject()
                .FirstOrDefault(x => string.Equals(x.Name, "evidenceConnectorIds", StringComparison.OrdinalIgnoreCase));
            IReadOnlySet<Guid>? snapshotEvidenceConnectorIds = evidenceConnectorIdsProperty.Value.ValueKind == JsonValueKind.Array
                ? ReadGuids(root, "evidenceConnectorIds")
                : null;
            var connectorAccountsProperty = root.EnumerateObject().FirstOrDefault(property =>
                property.Name.Equals("evidenceAccountIdsByConnector", StringComparison.OrdinalIgnoreCase));
            var connectorAccounts = connectorAccountsProperty.Value.ValueKind == JsonValueKind.Object
                ? JsonSerializer.Deserialize<Dictionary<long, HashSet<long>>>(connectorAccountsProperty.Value.GetRawText())
                    ?.ToDictionary(pair => pair.Key, pair => (IReadOnlySet<long>)pair.Value)
                : null;
            var snapshotEvidenceScope = parsed with
            {
                AccountIds = ReadInternalLongs(root, "evidenceAccountIds"),
                TechnicalPlatformIds = ReadInternalLongs(root, "evidenceTechnicalPlatformIds"),
                BusinessApplicationIds = ReadInternalLongs(root, "evidenceBusinessApplicationIds"),
                AccountIdsByConnector = connectorAccounts
            };
            return new CertificationExecutionScope(parsed, snapshotEvidenceScope, scopeJson, true, snapshotEvidenceConnectorIds);
        }

        // El snapshot persistido ya contiene identificadores internos y contextos congelados.
        // Sólo las definiciones de entrada pasan por la conversión de identificadores públicos.
        if (persistedSnapshot)
            return new CertificationExecutionScope(parsed, parsed, scopeJson, false);

        var definitionProperty = root.EnumerateObject()
            .FirstOrDefault(x => string.Equals(x.Name, "scopeDefinition", StringComparison.OrdinalIgnoreCase));
        if (definitionProperty.Value.ValueKind == JsonValueKind.Object)
        {
            if (_scopeResolver is null)
            {
                throw new InvalidOperationException("No se configuró el resolvedor requerido para ejecutar la campaña.");
            }

            var definition = CertificationScopeDefinitionParser.Parse(definitionProperty.Value.GetRawText());
            var resolvedDefinition = await _scopeResolver.ResolveDefinitionAsync(definition, cancellationToken);
            var resolvedAccessKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (resolvedDefinition.RoleIds.Count > 0)
            {
                resolvedAccessKinds.Add(CertificationAccessKinds.TechnicalRole);
            }
            if (resolvedDefinition.PermissionIds.Count > 0)
            {
                resolvedAccessKinds.Add(CertificationAccessKinds.TechnicalPermission);
            }
            if (resolvedAccessKinds.Count == 0)
            {
                resolvedAccessKinds.Add(EmptyTechnicalScopeAccessKind);
            }
            var definitionEvaluationScope = CertificationScope.All with
            {
                AccessKinds = resolvedAccessKinds,
                PersonIds = resolvedDefinition.PersonIds.ToHashSet(),
                AccountIds = resolvedDefinition.AccountIds.ToHashSet(),
                TechnicalPlatformIds = resolvedDefinition.TechnicalPlatformIds.ToHashSet(),
                BusinessApplicationIds = resolvedDefinition.BusinessApplicationIds.ToHashSet(),
                RoleIds = resolvedDefinition.RoleIds.ToHashSet(),
                PermissionIds = resolvedDefinition.PermissionIds.ToHashSet(),
                Criticalities = parsed.Criticalities,
                IncludeCompliant = parsed.IncludeCompliant,
                IncludeMissing = parsed.IncludeMissing,
                IncludeExcess = parsed.IncludeExcess,
                IncludeOrphans = parsed.IncludeOrphans,
                IncludeInactive = parsed.IncludeInactive
            };
            var resolvedForEvidence = new CertificationResolvedScope(
                resolvedDefinition.PersonIds,
                resolvedDefinition.AccountIds,
                resolvedDefinition.TechnicalPlatformIds,
                resolvedDefinition.BusinessApplicationIds,
                resolvedDefinition.RoleIds,
                resolvedDefinition.PermissionIds,
                resolvedDefinition.ConnectorIds,
                Array.Empty<CertificationScopeDimension>(),
                resolvedDefinition.Summary);
            var definitionEvidenceScope = await BuildEvidenceScopeAsync(
                definitionEvaluationScope,
                resolvedForEvidence,
                shouldExpandWithEffectiveAccesses: false,
                cancellationToken);
            var resolvedConnectorIds = resolvedDefinition.ConnectorIds.OrderBy(x => x).ToArray();
            var definitionEvidenceConnectorIds = (await _db.Connectors.AsNoTracking()
                .Where(x => resolvedConnectorIds.Contains(x.Id))
                .Select(x => x.PublicId)
                .ToListAsync(cancellationToken)).ToHashSet();
            var technicalScopeApplications = await BuildTechnicalScopeApplicationSnapshotsAsync(
                definitionEvaluationScope,
                cancellationToken);
            var definitionSnapshotJson = JsonSerializer.Serialize(new
            {
                scopeResolutionContract = "OriginScope",
                resolvedAt = DateTimeOffset.UtcNow,
                scopeDefinition = resolvedDefinition.Definition,
                selectionSummary = await CertificationScopeSelectionSummaryBuilder.BuildAsync(
                    resolvedDefinition.Definition, _scopeResolver, namesCapturedAtExecution: true, cancellationToken),
                personIds = definitionEvaluationScope.PersonIds.OrderBy(x => x),
                accountIds = definitionEvaluationScope.AccountIds.OrderBy(x => x),
                technicalPlatformIds = definitionEvaluationScope.TechnicalPlatformIds.OrderBy(x => x),
                businessApplicationIds = definitionEvaluationScope.BusinessApplicationIds.OrderBy(x => x),
                roleIds = definitionEvaluationScope.RoleIds.OrderBy(x => x),
                permissionIds = definitionEvaluationScope.PermissionIds.OrderBy(x => x),
                accessKinds = definitionEvaluationScope.AccessKinds.OrderBy(x => x),
                technicalScopeApplications,
                evidenceAccountIds = definitionEvidenceScope.AccountIds.OrderBy(x => x),
                evidenceTechnicalPlatformIds = definitionEvidenceScope.TechnicalPlatformIds.OrderBy(x => x),
                evidenceBusinessApplicationIds = definitionEvidenceScope.BusinessApplicationIds.OrderBy(x => x),
                evidenceConnectorIds = definitionEvidenceConnectorIds.OrderBy(x => x),
                criticalities = definitionEvaluationScope.Criticalities.OrderBy(x => x),
                definitionEvaluationScope.IncludeCompliant,
                definitionEvaluationScope.IncludeMissing,
                definitionEvaluationScope.IncludeExcess,
                definitionEvaluationScope.IncludeOrphans,
                definitionEvaluationScope.IncludeInactive,
                resolvedDefinition.Summary
            });

            return new CertificationExecutionScope(
                definitionEvaluationScope,
                definitionEvidenceScope,
                definitionSnapshotJson,
                true,
                definitionEvidenceConnectorIds);
        }

        var dimensions = CertificationScope.ParseDimensions(scopeJson);
        if (dimensions.Count == 0)
        {
            var legacyScope = await ResolveLegacyScopeAsync(scopeJson, cancellationToken);
            return new CertificationExecutionScope(legacyScope, legacyScope, scopeJson, false);
        }

        if (_scopeResolver is null)
        {
            throw new InvalidOperationException("No se configuró el resolvedor multidimensional requerido para ejecutar la campaña.");
        }

        var resolved = await _scopeResolver.ResolveAsync(dimensions, cancellationToken);
        var explicitAccountScope = ExplicitAccountScope(scopeJson);
        if (explicitAccountScope)
        {
            // El resolvedor organizativo deriva todas las Cuentas de los titulares.
            // Una selección de Cuentas conserva los IDs originales, incluso sin titular.
            var accountIds = resolved.Dimensions.FirstOrDefault()?.InternalIds.ToHashSet() ?? [];
            foreach (var dimension in resolved.Dimensions.Skip(1))
                accountIds.IntersectWith(dimension.InternalIds);
            var platforms = await _db.Accounts.AsNoTracking().Where(account => accountIds.Contains(account.Id))
                .Select(account => account.TechnicalPlatformId).Distinct().ToArrayAsync(cancellationToken);
            resolved = resolved with { AccountIds = accountIds.Order().ToArray(), TechnicalPlatformIds = platforms };
        }
        var evaluationScope = CertificationScope.All with
        {
            PersonIds = resolved.PersonIds.ToHashSet(),
            AccountIds = resolved.AccountIds.ToHashSet(),
            Criticalities = parsed.Criticalities,
            IncludeCompliant = parsed.IncludeCompliant,
            IncludeMissing = parsed.IncludeMissing,
            IncludeExcess = parsed.IncludeExcess,
            IncludeOrphans = parsed.IncludeOrphans,
            IncludeInactive = parsed.IncludeInactive
        };
        var evidenceScope = await BuildEvidenceScopeAsync(
            evaluationScope,
            resolved,
            shouldExpandWithEffectiveAccesses: !explicitAccountScope,
            cancellationToken);
        var snapshotJson = JsonSerializer.Serialize(new
        {
            scopeResolutionContract = "Dimensions",
            resolvedAt = DateTimeOffset.UtcNow,
            sourceDimensions = dimensions.Select(x => new
            {
                type = x.Type,
                ids = x.Ids ?? Array.Empty<Guid>(),
                includeDescendants = x.IncludeDescendants
            }),
            personIds = evaluationScope.PersonIds.OrderBy(x => x),
            evidenceAccountIds = evidenceScope.AccountIds.OrderBy(x => x),
            evidenceTechnicalPlatformIds = evidenceScope.TechnicalPlatformIds.OrderBy(x => x),
            evidenceBusinessApplicationIds = evidenceScope.BusinessApplicationIds.OrderBy(x => x),
            criticalities = evaluationScope.Criticalities.OrderBy(x => x),
            evaluationScope.IncludeCompliant,
            evaluationScope.IncludeMissing,
            evaluationScope.IncludeExcess,
            evaluationScope.IncludeOrphans,
            evaluationScope.IncludeInactive,
            resolved.Summary
        });

        return new CertificationExecutionScope(evaluationScope, evidenceScope, snapshotJson, true);
    }

    private async Task<IReadOnlyList<CertificationTechnicalScopeApplicationSnapshot>> BuildTechnicalScopeApplicationSnapshotsAsync(
        CertificationScope scope,
        CancellationToken cancellationToken
    )
    {
        var applicationIds = scope.BusinessApplicationIds.OrderBy(x => x).ToArray();
        if (applicationIds.Length == 0)
        {
            return Array.Empty<CertificationTechnicalScopeApplicationSnapshot>();
        }

        var platformIds = scope.TechnicalPlatformIds.OrderBy(x => x).ToArray();
        var applications = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => applicationIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var platforms = platformIds.Length == 0
            ? new Dictionary<long, TechnicalPlatform>()
            : await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .Where(x => platformIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

        var relationQuery = ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
            .Where(x => applicationIds.Contains(x.BusinessApplicationId));
        if (platformIds.Length > 0)
        {
            relationQuery = relationQuery.Where(x => platformIds.Contains(x.TechnicalPlatformId));
        }
        var relationPairs = await relationQuery
            .Select(x => new { x.BusinessApplicationId, x.TechnicalPlatformId })
            .ToListAsync(cancellationToken);

        var connectorLinksQuery =
            from applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                on applicationConnector.ConnectorId equals connector.Id
            where !applicationConnector.IsDeleted
                  && !connector.IsDeleted
                  && applicationIds.Contains(applicationConnector.BusinessApplicationId)
            select new
            {
                applicationConnector.BusinessApplicationId,
                connector.TechnicalConnection.TechnicalPlatformId,
                ConnectorId = connector.PublicId
            };
        if (platformIds.Length > 0)
        {
            connectorLinksQuery = connectorLinksQuery.Where(x => platformIds.Contains(x.TechnicalPlatformId));
        }
        var connectorLinks = await connectorLinksQuery.ToListAsync(cancellationToken);

        var pairs = relationPairs
            .Select(x => (
                BusinessApplicationId: x.BusinessApplicationId,
                TechnicalPlatformId: x.TechnicalPlatformId))
            .Concat(connectorLinks
                .Select(x => (
                    BusinessApplicationId: x.BusinessApplicationId,
                    TechnicalPlatformId: x.TechnicalPlatformId)))
            .Distinct()
            .ToList();
        var snapshots = new List<CertificationTechnicalScopeApplicationSnapshot>();
        foreach (var applicationId in applicationIds)
        {
            var application = applications.GetValueOrDefault(applicationId);
            var mappedPlatformIds = pairs
                .Where(x => x.BusinessApplicationId == applicationId)
                .Select(x => (long?)x.TechnicalPlatformId)
                .Distinct()
                .ToList();
            if (mappedPlatformIds.Count == 0)
            {
                mappedPlatformIds.Add(null);
            }

            foreach (var platformId in mappedPlatformIds)
            {
                var platform = platformId.HasValue ? platforms.GetValueOrDefault(platformId.Value) : null;
                var connectorIds = connectorLinks
                    .Where(x => x.BusinessApplicationId == applicationId
                        && (!platformId.HasValue
                                    || x.TechnicalPlatformId == platformId.Value))
                    .Select(x => x.ConnectorId)
                    .Distinct()
                    .OrderBy(x => x)
                    .ToList();
                snapshots.Add(new CertificationTechnicalScopeApplicationSnapshot(
                    platformId,
                    platform?.Code ?? string.Empty,
                    platform?.Name ?? "Plataforma no identificada",
                    applicationId,
                    application?.Code ?? string.Empty,
                    application?.Name ?? $"Aplicación {applicationId}",
                    connectorIds));
            }
        }

        return snapshots
            .OrderBy(x => x.TechnicalPlatformName)
            .ThenBy(x => x.ApplicationName)
            .ToList();
    }

    private async Task<CertificationScope> BuildEvidenceScopeAsync(
        CertificationScope evaluationScope,
        CertificationResolvedScope resolved,
        bool shouldExpandWithEffectiveAccesses,
        CancellationToken cancellationToken
    )
    {
        var technicalPlatformIds = resolved.TechnicalPlatformIds.ToHashSet();
        var businessApplicationIds = resolved.BusinessApplicationIds.ToHashSet();
        var effectiveAt = DateTimeOffset.UtcNow;

        if (shouldExpandWithEffectiveAccesses)
        {
            foreach (var personId in evaluationScope.PersonIds)
            {
                var effectiveAccess = await _effectiveAccess.CalculateAsync(personId, effectiveAt, cancellationToken);
                if (effectiveAccess is null)
                {
                    continue;
                }
                foreach (var access in effectiveAccess.Roles.Concat(effectiveAccess.Permissions))
                {
                    if (access.TechnicalPlatformId.HasValue) technicalPlatformIds.Add(access.TechnicalPlatformId.Value);
                    if (access.BusinessApplicationId.HasValue)
                    {
                        businessApplicationIds.Add(access.BusinessApplicationId.Value);
                    }
                }
            }
        }

        return evaluationScope with
        {
            AccountIds = resolved.AccountIds.ToHashSet(),
            TechnicalPlatformIds = technicalPlatformIds,
            BusinessApplicationIds = businessApplicationIds
        };
    }

    private async Task<CertificationScope> ResolveLegacyScopeAsync(
        string? scopeJson,
        CancellationToken cancellationToken
    )
    {
        var parsedWithInternalIds = CertificationScope.Parse(scopeJson);
        var parsed = parsedWithInternalIds with
        {
            PersonIds = new HashSet<long>(),
            AccountIds = new HashSet<long>(),
            OrganizationUnitIds = new HashSet<long>(),
            PositionIds = new HashSet<long>(),
            LaborRoleIds = new HashSet<long>(),
            TechnicalPlatformIds = new HashSet<long>(),
            BusinessApplicationIds = new HashSet<long>(),
            RoleIds = new HashSet<long>(),
            PermissionIds = new HashSet<long>()
        };
        if (string.IsNullOrWhiteSpace(scopeJson) || scopeJson.Trim() == "{}")
        {
            return parsed;
        }
        using var document = JsonDocument.Parse(scopeJson);
        var root = document.RootElement;
        PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(root);

        var accountNames = ReadStrings(root, "accounts", "accountNames", "usernames");
        var applicationCodes = ReadStrings(root, "applications", "applicationCodes");
        var technicalPlatformCodes = ReadStrings(root, "technicalPlatforms", "technicalPlatformCodes");
        var positionCodes = ReadStrings(root, "positions", "positionCodes");
        var laborRoleCodes = ReadStrings(root, "laborRoles", "functionalRoles", "laborRoleCodes");
        var roleCodes = ReadStrings(root, "roles", "roleCodes");
        var permissionCodes = ReadStrings(root, "permissions", "permissionCodes");

        var personIds = parsed.PersonIds.ToHashSet();
        var accountIds = parsed.AccountIds.ToHashSet();
        var organizationUnitIds = parsed.OrganizationUnitIds.ToHashSet();
        var businessApplicationIds = parsed.BusinessApplicationIds.ToHashSet();
        var technicalPlatformIds = parsed.TechnicalPlatformIds.ToHashSet();
        var positionIds = parsed.PositionIds.ToHashSet();
        var laborRoleIds = parsed.LaborRoleIds.ToHashSet();
        var roleIds = parsed.RoleIds.ToHashSet();
        var permissionIds = parsed.PermissionIds.ToHashSet();

        var personPublicIds = ReadGuids(root, "personIds", "persons", "personId");
        var accountPublicIds = ReadGuids(root, "accountIds", "accounts", "accountId");
        var applicationPublicIds = ReadGuids(root, "businessApplicationIds", "businessApplications", "businessApplicationId");
        var technicalPlatformPublicIds = ReadGuids(root, "technicalPlatformIds", "technicalPlatforms", "technicalPlatformId");
        var positionPublicIds = ReadGuids(root, "positionIds", "positions", "positionId");
        var laborRolePublicIds = ReadGuids(root, "laborRoleIds", "functionalRoleIds", "laborRoles", "laborRoleId");
        var rolePublicIds = ReadGuids(root, "roleIds", "roles", "technicalRoleId");
        var permissionPublicIds = ReadGuids(root, "permissionIds", "permissions", "technicalPermissionId");
        var organizationUnitPublicIds = ReadGuids(root, "organizationUnitIds", "organizationUnits", "orgUnitIds", "organizationUnitId");

        if (personPublicIds.Count > 0)
        {
            personIds.UnionWith(await _db.Persons.AsNoTracking().Where(x => personPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (accountPublicIds.Count > 0)
        {
            accountIds.UnionWith(await _db.Accounts.AsNoTracking().Where(x => accountPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (applicationPublicIds.Count > 0)
        {
            businessApplicationIds.UnionWith(await _db.BusinessApplications.AsNoTracking().Where(x => applicationPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (technicalPlatformPublicIds.Count > 0)
        {
            technicalPlatformIds.UnionWith(await _db.TechnicalPlatforms.AsNoTracking().Where(x => technicalPlatformPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (positionPublicIds.Count > 0)
        {
            positionIds.UnionWith(await _db.Positions.AsNoTracking().Where(x => positionPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (laborRolePublicIds.Count > 0)
        {
            laborRoleIds.UnionWith(await _db.LaborRoles.AsNoTracking().OperationallyEffective().Where(x => laborRolePublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (rolePublicIds.Count > 0)
        {
            roleIds.UnionWith(await _db.TechnicalRoles.AsNoTracking().Where(x => rolePublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (permissionPublicIds.Count > 0)
        {
            permissionIds.UnionWith(await _db.TechnicalPermissions.AsNoTracking().Where(x => permissionPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (organizationUnitPublicIds.Count > 0)
        {
            organizationUnitIds.UnionWith(await _db.OrganizationUnits.AsNoTracking().Where(x => organizationUnitPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(cancellationToken));
        }

        var includeOrganizationDescendants = true;
        var descendantsProperty = root.EnumerateObject().FirstOrDefault(x => string.Equals(x.Name, "includeOrganizationDescendants", StringComparison.OrdinalIgnoreCase));
        if (descendantsProperty.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            includeOrganizationDescendants = descendantsProperty.Value.GetBoolean();
        }
        else if (descendantsProperty.Value.ValueKind == JsonValueKind.String && bool.TryParse(descendantsProperty.Value.GetString(), out var parsedDescendants))
        {
            includeOrganizationDescendants = parsedDescendants;
        }

        if (includeOrganizationDescendants && organizationUnitIds.Count > 0)
        {
            var organizationTree = await _db.OrganizationUnits.AsNoTracking()
                .Where(x => !x.IsDeleted)
                .Select(x => new { x.Id, x.ParentOrganizationUnitId })
                .ToListAsync(cancellationToken);
            var expanded = organizationUnitIds.ToHashSet();
            var changed = true;
            while (changed)
            {
                changed = false;
                foreach (var unit in organizationTree)
                {
                    if (unit.ParentOrganizationUnitId.HasValue && expanded.Contains(unit.ParentOrganizationUnitId.Value) && expanded.Add(unit.Id))
                    {
                        changed = true;
                    }
                }
            }
            organizationUnitIds.UnionWith(expanded);
        }

        if (accountNames.Count > 0)
        {
            accountIds.UnionWith(await _db.Accounts.AsNoTracking().Where(x => accountNames.Contains(x.Username)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (applicationCodes.Count > 0)
        {
            businessApplicationIds.UnionWith(await _db.BusinessApplications.AsNoTracking().Where(x => applicationCodes.Contains(x.Code)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (technicalPlatformCodes.Count > 0)
        {
            technicalPlatformIds.UnionWith(await _db.TechnicalPlatforms.AsNoTracking().Where(x => technicalPlatformCodes.Contains(x.Code)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (positionCodes.Count > 0)
        {
            positionIds.UnionWith(await _db.Positions.AsNoTracking().Where(x => positionCodes.Contains(x.Code)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (laborRoleCodes.Count > 0)
        {
            laborRoleIds.UnionWith(await _db.LaborRoles.AsNoTracking().OperationallyEffective().Where(x => laborRoleCodes.Contains(x.Code)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (roleCodes.Count > 0)
        {
            roleIds.UnionWith(await _db.TechnicalRoles.AsNoTracking().Where(x => roleCodes.Contains(x.Code)).Select(x => x.Id).ToListAsync(cancellationToken));
        }
        if (permissionCodes.Count > 0)
        {
            permissionIds.UnionWith(await _db.TechnicalPermissions.AsNoTracking().Where(x => permissionCodes.Contains(x.Code)).Select(x => x.Id).ToListAsync(cancellationToken));
        }

        // Una campaña por persona se guarda con PublicId desde el navegador. Se
        // resuelve a claves internas y se deriva el conjunto real de cuentas y
        // plataformas antes de capturar evidencia, evitando certificar todo el banco.
        if (personIds.Count > 0)
        {
            var personAccountsQuery = _db.Accounts.AsNoTracking().Where(x => personIds.Contains(x.PersonId ?? 0));
            if (businessApplicationIds.Count > 0)
            {
                personAccountsQuery = personAccountsQuery.Where(x =>
                _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters().Any(link =>
                    !link.IsDeleted
                    && link.AccountTechnicalConnection.AccountId == x.Id
                    && businessApplicationIds.Contains(link.BusinessApplicationConnector.BusinessApplicationId)));
            }
            if (technicalPlatformIds.Count > 0)
            {
                personAccountsQuery = personAccountsQuery.Where(x => technicalPlatformIds.Contains(x.TechnicalPlatformId));
            }
            var personAccounts = await personAccountsQuery.Select(x => new { x.Id, x.PersonId, x.TechnicalPlatformId }).ToListAsync(cancellationToken);
            accountIds.UnionWith(personAccounts.Select(x => x.Id));
            technicalPlatformIds.UnionWith(personAccounts.Select(x => x.TechnicalPlatformId));
            var personAccountIds = personAccounts.Select(x => x.Id).ToArray();
            businessApplicationIds.UnionWith(await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && personAccountIds.Contains(x.AccountTechnicalConnection.AccountId))
                .Select(x => x.BusinessApplicationConnector.BusinessApplicationId)
                .Distinct()
                .ToListAsync(cancellationToken));
        }

        if (accountIds.Count > 0)
        {
            var selectedAccounts = await _db.Accounts.AsNoTracking().Where(x => accountIds.Contains(x.Id)).Select(x => new { x.PersonId, x.TechnicalPlatformId }).ToListAsync(cancellationToken);
            personIds.UnionWith(selectedAccounts.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value));
            technicalPlatformIds.UnionWith(selectedAccounts.Select(x => x.TechnicalPlatformId));
            businessApplicationIds.UnionWith(await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountTechnicalConnection.AccountId))
                .Select(x => x.BusinessApplicationConnector.BusinessApplicationId)
                .Distinct()
                .ToListAsync(cancellationToken));
        }

        return parsed with
        {
            PersonIds = personIds,
            AccountIds = accountIds,
            OrganizationUnitIds = organizationUnitIds,
            BusinessApplicationIds = businessApplicationIds,
            TechnicalPlatformIds = technicalPlatformIds,
            PositionIds = positionIds,
            LaborRoleIds = laborRoleIds,
            RoleIds = roleIds,
            PermissionIds = permissionIds
        };
    }

    private static HashSet<Guid> ReadGuids(
        JsonElement root,
        params string[] names
    )
    {
        var result = new HashSet<Guid>();
        foreach (var name in names)
        {
            var property = root.EnumerateObject().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (property.Value.ValueKind == JsonValueKind.Undefined)
            {
                continue;
            }
            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (Guid.TryParse(item.ToString(), out var guid))
                    {
                        result.Add(guid);
                    }
                }
            }
            else if (Guid.TryParse(property.Value.ToString(), out var single))
            {
                result.Add(single);
            }
        }
        return result;
    }

    private static HashSet<long> ReadInternalLongs(
        JsonElement root,
        params string[] names
    )
    {
        var result = new HashSet<long>();
        foreach (var name in names)
        {
            var property = root.EnumerateObject().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (property.Value.ValueKind == JsonValueKind.Undefined)
            {
                continue;
            }
            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (long.TryParse(item.ToString(), out var number) && number > 0)
                    {
                        result.Add(number);
                    }
                }
            }
            else if (long.TryParse(property.Value.ToString(), out var single) && single > 0)
            {
                result.Add(single);
            }
        }
        return result;
    }

    private static HashSet<string> ReadStrings(
        JsonElement root,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            var property = root.EnumerateObject().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (property.Value.ValueKind == JsonValueKind.Undefined)
            {
                continue;
            }
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (property.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }
                    var text = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text) && !long.TryParse(text, out _))
                    {
                        result.Add(text);
                    }
                }
            }
            else if (property.Value.ValueKind == JsonValueKind.String)
            {
                var text = property.Value.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(text) && !long.TryParse(text, out _))
                {
                    result.Add(text);
                }
            }
            return result;
        }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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

        var isActivePerson = await _db.Persons.AsNoTracking()
            .AnyAsync(
                x => !x.IsDeleted
                    && x.Id == ownerPersonId.Value
                    && ActiveCertifierEmploymentStatuses.Contains(x.EmploymentStatus ?? string.Empty),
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

    private static CertificationCampaignSummary ToCampaignSummary(
        CertificationCampaign campaign,
        CertificationCampaignRun? run
    )
    {
        var (scopeType, scopeName) = DescribeScope(campaign.ScopeJson, campaign.Type);
        return new CertificationCampaignSummary(
            campaign.PublicId,
            campaign.Code,
            campaign.Name,
            campaign.Type,
            scopeName,
            scopeType,
            campaign.Status,
            run?.FinishedAt ?? campaign.LastExecutedAt,
            run?.Status ?? campaign.LastExecutionStatus,
            run?.TotalItems ?? 0,
            run?.CompliantCount ?? 0,
            run?.MissingCount ?? 0,
            run?.ExcessCount ?? 0,
            run?.OrphanCount ?? 0,
            run?.ForbiddenCount ?? 0,
            run?.RemediationCount ?? 0,
            run?.EvaluationVersion ?? campaign.EvaluationVersion,
            campaign.StartDate,
            Convert.ToBase64String(campaign.RowVersion),
            RecurrenceFrequency: campaign.RecurrenceFrequency,
            RecurrenceWeekDay: campaign.RecurrenceWeekDay,
            RecurrenceDayMode: campaign.RecurrenceDayMode,
            RecurrenceDayOfMonth: campaign.RecurrenceDayOfMonth,
            RecurrenceWeekOrdinal: campaign.RecurrenceWeekOrdinal,
            RecurrenceMonthInterval: campaign.RecurrenceMonthInterval,
            RecurrenceMonth: campaign.RecurrenceMonth,
            RecurrenceStatus: campaign.RecurrenceStatus,
            RecurrenceStartLocal: campaign.RecurrenceStartLocal,
            RecurrenceEndLocalDate: campaign.RecurrenceEndLocalDate,
            RecurrenceMaxOccurrences: campaign.RecurrenceMaxOccurrences,
            RecurrenceRevision: campaign.RecurrenceRevision,
            RecurrenceGeneratedOccurrences: campaign.RecurrenceGeneratedOccurrences,
            NextOccurrenceAt: campaign.NextOccurrenceAt,
            CronExpression: campaign.Schedule,
            ScheduleDescription: RecurrenceDescription(campaign),
            ConfiguredStartAt: ConfiguredStartAt(campaign.ScopeJson),
            EndDate: campaign.EndDate);
    }

    private static string ConfiguredStartAt(
        string? scopeJson
    )
    {
        if (string.IsNullOrWhiteSpace(scopeJson))
        {
            return string.Empty;
        }
        try
        {
            using var document = JsonDocument.Parse(scopeJson);
            var root = document.RootElement;
            if (root.TryGetProperty("startAt", out var startAt) && startAt.ValueKind == JsonValueKind.String)
            {
                return startAt.GetString()?.Trim() ?? string.Empty;
            }
            if (root.TryGetProperty("StartAt", out startAt) && startAt.ValueKind == JsonValueKind.String)
            {
                return startAt.GetString()?.Trim() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
        }
        return string.Empty;
    }

    private static string RecurrenceDescription(
        CertificationCampaign campaign
    )
    {
        if (string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency) || !campaign.RecurrenceStartLocal.HasValue)
        {
            return string.Empty;
        }
        return CertificationRecurrenceSchedule.Describe(new CertificationRecurrenceDefinition(
            campaign.RecurrenceFrequency,
            campaign.RecurrenceStartLocal.Value,
            Enum.TryParse<DayOfWeek>(campaign.RecurrenceWeekDay, out var weekDay) ? weekDay : null,
            string.IsNullOrWhiteSpace(campaign.RecurrenceDayMode) ? null : campaign.RecurrenceDayMode,
            campaign.RecurrenceDayOfMonth,
            string.IsNullOrWhiteSpace(campaign.RecurrenceWeekOrdinal) ? null : campaign.RecurrenceWeekOrdinal,
            campaign.RecurrenceMonthInterval,
            campaign.RecurrenceMonth,
            campaign.RecurrenceEndLocalDate,
            campaign.RecurrenceMaxOccurrences));
    }

    private static T? Deserialize<T>(
        string json
    )
    {
        try { return JsonSerializer.Deserialize<T>(json); }
        catch { return default; }
    }

    private static (string Type, string Name) DescribeScope(
        string? json,
        string campaignType
    )
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}")
        {
            return (campaignType, "Todo el universo elegible");
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            var properties = document.RootElement.EnumerateObject().ToList();
            var explicitType = properties.FirstOrDefault(x => string.Equals(x.Name, "scopeType", StringComparison.OrdinalIgnoreCase));
            var explicitName = properties.FirstOrDefault(x => string.Equals(x.Name, "scopeName", StringComparison.OrdinalIgnoreCase));
            var type = explicitType.Value.ValueKind == JsonValueKind.String
                ? explicitType.Value.GetString()?.Trim()
                : null;
            var name = explicitName.Value.ValueKind == JsonValueKind.String
                ? explicitName.Value.GetString()?.Trim()
                : null;
            if (!string.IsNullOrWhiteSpace(type) || !string.IsNullOrWhiteSpace(name))
            {
                return (string.IsNullOrWhiteSpace(type) ? campaignType : type!, string.IsNullOrWhiteSpace(name) ? "Alcance definido" : name!);
            }

            var scopeDefinition = properties.FirstOrDefault(x => string.Equals(x.Name, "scopeDefinition", StringComparison.OrdinalIgnoreCase));
            if (scopeDefinition.Value.ValueKind == JsonValueKind.Object)
            {
                var definition = CertificationScopeDefinitionParser.Parse(scopeDefinition.Value.GetRawText());
                var organizationalCount = definition.OrganizationalSelection.Dimensions?
                    .Sum(dimension => dimension.IncludedIds?.Count ?? 0) ?? 0;
                var technicalCount = definition.TechnicalSelection.Dimensions?
                    .Sum(dimension => dimension.IncludedIds?.Count ?? 0) ?? 0;
                var organizationalName = definition.OrganizationalSelection.All
                    ? "Todas las Identidades"
                    : $"Selección organizativa ({organizationalCount})";
                var technicalName = definition.TechnicalSelection.All
                    ? "Todos los elementos técnicos"
                    : $"Selección técnica ({technicalCount})";
                var scopeName = definition.Orientation == CertificationScopeOrientations.TechnicalToOrganizational
                    ? $"{technicalName} → {organizationalName}"
                    : $"{organizationalName} → {technicalName}";
                return (definition.Orientation, scopeName);
            }

            var meaningful = properties
                .Where(x => x.Value.ValueKind is JsonValueKind.Array or JsonValueKind.String or JsonValueKind.Number)
                .FirstOrDefault(x => !string.Equals(x.Name, "executionMode", StringComparison.OrdinalIgnoreCase)
                                     && !string.Equals(x.Name, "evidenceMode", StringComparison.OrdinalIgnoreCase)
                                     && !string.Equals(x.Name, "requestId", StringComparison.OrdinalIgnoreCase));
            if (meaningful.Value.ValueKind == JsonValueKind.Undefined)
            {
                return (campaignType, "Alcance definido");
            }
            var count = meaningful.Value.ValueKind == JsonValueKind.Array ? meaningful.Value.GetArrayLength() : 1;
            return (meaningful.Name, $"{meaningful.Name}: {count}");
        }
        catch { return (campaignType, "Alcance definido"); }
    }

    private static string NormalizeSource(
        string source
    )
    {
        return string.IsNullOrWhiteSpace(source) ? "UI" : source.Trim()[..Math.Min(40, source.Trim().Length)];
    }
    private static string PeopleLabel(
        int count
    )
    {
        return $"{count} {(count == 1 ? "Identidad" : "Identidades")}";
    }
    private static string SourcesLabel(
        int count
    )
    {
        return $"{count} {(count == 1 ? "fuente" : "fuentes")}";
    }
    private static CertificationEvidencePreparationResult MergeRetriedEvidence(
        CertificationEvidencePreparationResult retried,
        IReadOnlyList<CertificationEvidenceSourceResult> inheritedSources
    )
    {
        var sources = inheritedSources
            .Concat(retried.Sources)
            .GroupBy(source => source.ConnectorId)
            .Select(group => group.Last())
            .OrderBy(source => source.ConnectorCode, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var warnings = retried.Warnings
            .Concat(inheritedSources.Count == 0
                ? Array.Empty<string>()
                : new[] { $"Se heredó evidencia válida de {SourcesLabel(inheritedSources.Count)} de la ejecución anterior." })
            .ToList();
        return new CertificationEvidencePreparationResult(
            retried.Errors.Count == 0
            && sources.All(source => CertificationEvidenceSourceEvaluator.IsAvailable(source)
                                     || CertificationEvidenceSourceEvaluator.IsNotApplicable(source)),
            retried.CapturedAt,
            sources,
            retried.Errors,
            warnings);
    }
    private static string ResolveEvidenceStatus(
        int availableSources,
        int unavailableSources,
        bool allSourcesSucceeded
    )
    {
        return availableSources == 0
            ? CertificationEvidenceStatuses.None
            : unavailableSources == 0 && allSourcesSucceeded
                ? CertificationEvidenceStatuses.Complete
                : CertificationEvidenceStatuses.Partial;
    }

    private static string ReadUseCaseMessage(object? value, string fallback)
    {
        if (value is null)
        {
            return fallback;
        }
        try
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(value));
            foreach (var name in new[] { "message", "error" })
            {
                if (document.RootElement.TryGetProperty(name, out var property)
                    && property.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(property.GetString()))
                {
                    return property.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
        }
        return fallback;
    }

    private sealed record FormalPersonContextRow(
        long AssignmentId,
        long PersonId,
        bool IsPrimary,
        long OrganizationUnitPositionId,
        long PositionId,
        string PositionCode,
        string PositionName,
        long OrganizationUnitId,
        string OrganizationUnitName
    );

    private sealed record OrganizationUnitContextRow(
        long Id,
        long? ParentOrganizationUnitId,
        string Code,
        string Name
    );

    private sealed record AgilePersonContext(
        long PersonId,
        CertificationAgileRoleContext Context
    );

    private sealed record RetryEvidenceContext(
        IReadOnlySet<Guid> ConnectorIds,
        IReadOnlyList<CertificationEvidenceSourceResult> InheritedSources,
        string ScopeSnapshotJson
    );

    private sealed record CertificationTechnicalScopeApplicationSnapshot(
        long? TechnicalPlatformId,
        string TechnicalPlatformCode,
        string TechnicalPlatformName,
        long BusinessApplicationId,
        string ApplicationCode,
        string ApplicationName,
        IReadOnlyList<Guid> ConnectorIds
    );

    private sealed record CertificationExecutionScope(
        CertificationScope EvaluationScope,
        CertificationScope EvidenceScope,
        string SnapshotJson,
        bool ResolvedFromDimensions,
        IReadOnlySet<Guid>? EvidenceConnectorIds = null
    )
    {
        // Una población congelada vacía no equivale a una consulta sin filtro.
        public bool PopulationResolved => ResolvedFromDimensions || TryReadPersonContexts(SnapshotJson, out _);
    }

    private async Task<CertificationEvidencePackage> CreateCertificationEvidencePackageAsync(
        CertificationCampaign campaign,
        CertificationCampaignRun run,
        CertificationEvidencePreparationResult evidence,
        IReadOnlyList<CertificationItem> items,
        CancellationToken cancellationToken
    )
    {
        var package = new CertificationEvidencePackage
        {
            CertificationCampaignRunId = run.Id,
            Name = $"Evidencia de {campaign.Name} / {run.RunNumber}",
            Status = "Generated",
            GeneratedAt = DateTimeOffset.UtcNow,
            ScopeSummaryJson = run.ScopeSnapshotJson,
            StorageReference = $"database://certificationcampaignruns/{run.PublicId}"
        };
        package.PackageNumber = $"CERT-EVID-{package.GeneratedAt:yyyyMMdd}-{package.PublicId:N}";
        _db.CertificationEvidencePackages.Add(package);
        await _db.SaveChangesAsync(cancellationToken);

        var packageItems = CertificationEvidencePackageContentBuilder.BuildItems(
            package.Id,
            campaign,
            run,
            evidence,
            items).ToList();
        await AccountDiscoveryEvidencePackageWriter.AddAsync(_db, package.Id, run.Id, packageItems, cancellationToken);

        _db.CertificationEvidencePackageItems.AddRange(packageItems);
        package.IntegrityHash = CertificationEvidencePackageContentBuilder.ComputeIntegrityHash(packageItems);
        // El paquete solo se declara sellado después de persistir el contenido
        // completo y calcular una huella determinística sobre todos sus ítems.
        package.Status = "Sealed";
        await _db.SaveChangesAsync(cancellationToken);
        return package;
    }

}
