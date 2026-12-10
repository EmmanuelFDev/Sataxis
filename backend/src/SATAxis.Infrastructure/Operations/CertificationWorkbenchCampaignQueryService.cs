using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Querying;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class CertificationWorkbenchCampaignQueryService
{
    private readonly IApplicationDataSession _db;
    private readonly CertificationWorkbenchCurrentActorResolver _currentActorResolver;
    private readonly CertificationWorkbenchPublicProjectionService _publicProjectionService;

    internal CertificationWorkbenchCampaignQueryService(
        IApplicationDataSession db,
        CertificationWorkbenchCurrentActorResolver currentActorResolver,
        CertificationWorkbenchPublicProjectionService publicProjectionService
    )
    {
        _db = db;
        _currentActorResolver = currentActorResolver;
        _publicProjectionService = publicProjectionService;
    }

    internal async Task<IReadOnlyList<CertificationCampaignTableRow>> GetCampaignsAsync(
        IQueryable<CertificationCampaign> query,
        bool canDeleteCampaigns,
        CancellationToken cancellationToken,
        Func<CertificationCampaign, bool>? canManageCampaign = null
    )
    {
        using var budget=ReportReadBudget.Current is null?ReportReadBudget.Begin():null;
        var campaigns = await ReadCampaignTableRootsAsync(query,cancellationToken);
        var companyIds = campaigns
            .Where(x => x.CompanyId.HasValue)
            .Select(x => x.CompanyId!.Value)
            .Distinct()
            .ToArray();
        var companies = await _db.QueryAll<Company>()
            .Where(x => companyIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(
                x => x.Id,
                x => x.PublicId,
                cancellationToken
            );
        var ownerPersonIds = campaigns
            .Where(x => x.OwnerPersonId.HasValue)
            .Select(x => x.OwnerPersonId!.Value)
            .Distinct()
            .ToArray();
        var owners = await _db.QueryAll<Person>()
            .Where(x => ownerPersonIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(
                x => x.Id,
                x => x.PublicId,
                cancellationToken
            );
        var campaignPublicIds = campaigns.ToDictionary(campaign => campaign.Id, campaign => campaign.PublicId);
        var governedOperationsByCampaign = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.CertificationCampaignEntityType,
            campaignPublicIds,
            cancellationToken);
        var pendingOperationsByCampaign = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(CertificationCampaign),
            campaignPublicIds, governedOperationsByCampaign, cancellationToken);
        var campaignIds = campaignPublicIds.Keys.ToArray();
        var activeRunTaskIds=_db.QueryAll<ExecutionQueueItem>().Where(item=>!item.IsDeleted
            &&item.EntityType==nameof(CertificationCampaignRun)&&item.EntityId.HasValue
            &&(item.JobType==CertificationCampaignQueueJobTypes.Execute||item.JobType==CertificationCampaignQueueJobTypes.RetryFailedSources
                ||item.JobType==CertificationCampaignQueueJobTypes.RemediateRun)
            &&(item.Status==ExecutionQueueStatuses.Paused||item.Status==ExecutionQueueStatuses.Scheduled
                ||item.Status==ExecutionQueueStatuses.Queued||item.Status==ExecutionQueueStatuses.Retry||item.Status==ExecutionQueueStatuses.Running))
            .Select(item=>item.EntityId!.Value);
        var campaignRuns = await _db.QueryAll<CertificationCampaignRun>()
            .Where(run => campaignIds.Contains(run.CertificationCampaignId)
                &&(run.Status==CertificationCampaignRunStatuses.Running||run.Status==CertificationCampaignRunStatuses.Paused
                    ||activeRunTaskIds.Contains(run.Id)))
            .Select(run => new
            {
                run.CertificationCampaignId,
                run.PublicId,
                run.Status,
                run.StartedAt,
                run.Id
            })
            .ToListAsync(cancellationToken);
        var campaignByRunId = campaignRuns.ToDictionary(run => run.Id, run => run.CertificationCampaignId);
        var campaignRunIds = campaignByRunId.Keys.ToArray();
        var activeRunPublicIdsByCampaign = campaignRuns
            .Where(run => run.Status is CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused)
            .GroupBy(run => run.CertificationCampaignId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderByDescending(run => run.StartedAt)
                    .ThenByDescending(run => run.Id)
                    .First()
                    .PublicId);
        var activeWorkItems = await _db.QueryAll<ExecutionQueueItem>()
            .Where(item => !item.IsDeleted
                && (item.JobType == CertificationCampaignQueueJobTypes.Execute
                    || item.JobType == CertificationCampaignQueueJobTypes.RetryFailedSources
                    || item.JobType == CertificationCampaignQueueJobTypes.RemediateRun)
                && item.EntityId.HasValue
                && ((item.EntityType == nameof(CertificationCampaign) && campaignIds.Contains(item.EntityId.Value))
                    || (item.EntityType == nameof(CertificationCampaignRun) && campaignRunIds.Contains(item.EntityId.Value)))
                && (item.Status == ExecutionQueueStatuses.Paused
                    || item.Status == ExecutionQueueStatuses.Scheduled
                    || item.Status == ExecutionQueueStatuses.Queued
                    || item.Status == ExecutionQueueStatuses.Retry
                    || item.Status == ExecutionQueueStatuses.Running))
            .Select(item => new
            {
                item.Id,
                item.EntityType,
                item.JobType,
                CampaignId = item.EntityId!.Value,
                item.PublicId,
                item.Status,
                item.AvailableAt,
                item.StartedAt,
                item.ProgressPercent,
                item.ProgressCurrent,
                item.ProgressTotal,
                item.ProgressMessage,
                item.LastProgressAt,
                item.PauseRequested,
                item.CancelRequested,
                item.ErrorMessage
            })
            .ToListAsync(cancellationToken);
        var activeExecutionByCampaign = activeWorkItems
            .Where(item => CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType))
            .GroupBy(item => item.EntityType == nameof(CertificationCampaignRun) ? campaignByRunId[item.CampaignId] : item.CampaignId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(item => item.Id).First());
        var campaignsWithActiveWorkSet = activeWorkItems
            .Select(item => item.EntityType == nameof(CertificationCampaignRun) ? campaignByRunId[item.CampaignId] : item.CampaignId).ToHashSet();
        var pendingScheduleByCampaign = activeWorkItems
            .Where(item => item.EntityType == nameof(CertificationCampaign)
                && item.JobType == CertificationCampaignQueueJobTypes.Execute
                && item.Status is ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Queued
                && !item.StartedAt.HasValue && !item.CancelRequested)
            .GroupBy(item => item.CampaignId)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(item => item.Id).First().AvailableAt);

        return campaigns.Select(campaign =>
        {
            var governedOperations = governedOperationsByCampaign.GetValueOrDefault(campaign.Id) ?? [];
            var activeChange = governedOperations.FirstOrDefault(operation => operation.BlocksEntityOperations);
            var activeDeletion = governedOperations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.Delete
                && (operation.BlocksEntityOperations));
            var draft = string.Equals(
                campaign.Status,
                CertificationCampaignStatuses.Draft,
                StringComparison.OrdinalIgnoreCase
            );
            var hasActiveWork = campaignsWithActiveWorkSet.Contains(campaign.Id);
            var activeExecution = activeExecutionByCampaign.GetValueOrDefault(campaign.Id);
            CertificationCampaignRunLiveProgress? activeRunProgress = null;
            if (activeExecution is not null)
            {
                var overall = ExecutionQueueOverallSummaryFactory.Create(
                    activeExecution.Status,
                    activeExecution.ProgressPercent,
                    activeExecution.ProgressCurrent,
                    activeExecution.ProgressTotal,
                    activeExecution.ProgressMessage,
                    children: null);
                activeRunProgress = new CertificationCampaignRunLiveProgress(
                    activeExecution.PublicId,
                    overall.Status,
                    overall.IsTerminal,
                    overall.ProgressPercent,
                    overall.ProgressCurrent,
                    overall.ProgressTotal,
                    overall.ProgressMessage,
                    ExecutionQueuePublicSerialization.SanitizeText(activeExecution.ErrorMessage),
                    activeExecution.LastProgressAt, activeExecution.PauseRequested, activeExecution.CancelRequested);
            }
            var executionMode = ResolveExecutionMode(campaign.ScopeJson);
            DateTimeOffset? nextExecutionAt = null;
            if (!draft && campaign.RecurrenceStatus == CertificationCampaignRecurrenceStatuses.Active)
                nextExecutionAt = campaign.NextOccurrenceAt;
            else if (campaign.Status == CertificationCampaignStatuses.Scheduled
                && (executionMode == CertificationSchedulingPolicy.ScheduleOnce || campaign.Schedule == "Once")
                && pendingScheduleByCampaign.TryGetValue(campaign.Id, out var scheduledAt))
                nextExecutionAt = scheduledAt;
            var canManage = canManageCampaign?.Invoke(campaign) ?? true;
            var deleteBlockReason = !canDeleteCampaigns || !canManage
                ? "No tenés permiso para eliminar esta campaña."
                : activeDeletion is not null
                    ? "La campaña ya tiene una eliminación pendiente."
                    : activeChange is not null
                        ? "La campaña tiene un cambio gobernado pendiente."
                    : CertificationCampaignDeletionPolicy.GetBlockReason(campaign.Status, campaign.RecurrenceStatus,
                        activeRunPublicIdsByCampaign.ContainsKey(campaign.Id), hasActiveWork);
            return new CertificationCampaignTableRow
            {
                Id = campaign.PublicId,
                RowVersion = Convert.ToBase64String(campaign.RowVersion),
                ActiveRunId = activeRunPublicIdsByCampaign.TryGetValue(campaign.Id, out var activeRunId)
                    ? activeRunId
                    : (Guid?)null,
                ActiveRunProgress=activeRunProgress,
                PublicId=campaign.PublicId,
                Code=campaign.Code,
                Name=campaign.Name,
                Status=campaign.Status,
                ExecutionMode=executionMode,
                StartDate=campaign.StartDate,
                EndDate=campaign.EndDate,
                CompanyId = campaign.CompanyId.HasValue
                    ? companies.GetValueOrDefault(campaign.CompanyId.Value)
                    : (Guid?)null,
                OwnerPersonId = campaign.OwnerPersonId.HasValue
                    ? owners.GetValueOrDefault(campaign.OwnerPersonId.Value)
                    : (Guid?)null,
                VersionNumber=campaign.VersionNumber,
                RecurrenceFrequency=campaign.RecurrenceFrequency,
                RecurrenceWeekDay=campaign.RecurrenceWeekDay,
                RecurrenceDayMode=campaign.RecurrenceDayMode,
                RecurrenceDayOfMonth=campaign.RecurrenceDayOfMonth,
                RecurrenceWeekOrdinal=campaign.RecurrenceWeekOrdinal,
                RecurrenceMonthInterval=campaign.RecurrenceMonthInterval,
                RecurrenceMonth=campaign.RecurrenceMonth,
                RecurrenceStartLocal=campaign.RecurrenceStartLocal,
                RecurrenceEndLocalDate=campaign.RecurrenceEndLocalDate,
                RecurrenceMaxOccurrences=campaign.RecurrenceMaxOccurrences,
                RecurrenceRevision=campaign.RecurrenceRevision,
                RecurrenceGeneratedOccurrences=campaign.RecurrenceGeneratedOccurrences,
                RecurrenceStatus=campaign.RecurrenceStatus,
                NextOccurrenceAt=campaign.NextOccurrenceAt,
                NextExecutionAt=nextExecutionAt,
                CronExpression = campaign.Schedule,
                ScheduleDescription = string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency)
                    ? null
                    : CertificationRecurrenceSchedule.Describe(
                        CertificationWorkbenchRecurrenceDefinitionFactory.FromCampaign(campaign)
                    ),
                CanEdit = draft && activeChange is null && canManage,
                EditBlockReason = !canManage
                    ? "No tenés permiso para gestionar esta campaña."
                    : activeDeletion is not null
                    ? "La campaña tiene una eliminación pendiente y no puede modificarse ni ejecutarse."
                    : activeChange is not null
                        ? "La campaña tiene un cambio gobernado pendiente y no puede modificarse."
                    : draft
                        ? null
                        : "Sólo se pueden editar campañas en estado Borrador. Creá una nueva versión para conservar la historia.",
                DeletionPending = activeDeletion is not null,
                DeletionTaskId = activeDeletion?.TaskId,
                CanDelete = deleteBlockReason is null,
                DeleteBlockReason=deleteBlockReason,
                GovernedOperations=governedOperations,
                PendingOperations = pendingOperationsByCampaign.GetValueOrDefault(campaign.Id) ?? []
            };
        }).ToArray();
    }

    private static string ResolveExecutionMode(string scopeJson)
    {
        try
        {
            using var document = JsonDocument.Parse(scopeJson);
            var value = CertificationWorkbenchPayloadReader.StringProp(
                document.RootElement,
                "executionMode"
            );
            return value is not null && CertificationSchedulingPolicy.IsSupportedExecutionMode(value)
                ? value
                : CertificationSchedulingPolicy.RunNow;
        }
        catch (JsonException)
        {
            // Los registros históricos sin payload válido conservan el comportamiento previo.
            return CertificationSchedulingPolicy.RunNow;
        }
    }

    internal async Task<IReadOnlyList<GovernedOperationSummaryDto>> GetGovernedOperationsAsync(
        CertificationCampaign campaign,
        CancellationToken cancellationToken
    )
    {
        var operations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.CertificationCampaignEntityType,
            new Dictionary<long, Guid> { [campaign.Id] = campaign.PublicId },
            cancellationToken);
        return operations.GetValueOrDefault(campaign.Id) ?? [];
    }

    internal async Task<object> GetCampaignDetailAsync(
        CertificationCampaign campaign,
        bool administrator,
        CancellationToken cancellationToken
    )
    {
        var itemsRaw = await _db.QueryAll<CertificationItem>()
            .Where(x => !x.IsDeleted && x.CertificationCampaignId == campaign.Id)
            .OrderBy(x => x.SequenceNumber)
            .ToListAsync(cancellationToken);
        var runsRaw = await _db.QueryAll<CertificationCampaignRun>()
            .Where(x => !x.IsDeleted && x.CertificationCampaignId == campaign.Id)
            .OrderByDescending(x => x.StartedAt)
            .ToListAsync(cancellationToken);
        var actor = await _currentActorResolver.ResolveAsync(cancellationToken);
        var personIds = itemsRaw
            .Where(x => x.PersonId.HasValue)
            .Select(x => x.PersonId!.Value)
            .Distinct()
            .ToList();
        var accountIds = itemsRaw
            .Where(x => x.AccountId.HasValue)
            .Select(x => x.AccountId!.Value)
            .Distinct()
            .ToList();
        var appIds = itemsRaw
            .Where(x => x.BusinessApplicationId.HasValue)
            .Select(x => x.BusinessApplicationId!.Value)
            .Distinct()
            .ToList();
        var technicalPlatformIds = itemsRaw
            .Where(x => x.TechnicalPlatformId.HasValue)
            .Select(x => x.TechnicalPlatformId!.Value)
            .Distinct()
            .ToList();
        var permissionIds = itemsRaw
            .Where(x => x.TechnicalPermissionId.HasValue)
            .Select(x => x.TechnicalPermissionId!.Value)
            .Distinct()
            .ToList();
        var people = await _db.QueryAll<Person>()
            .Where(x => personIds.Contains(x.Id))
            .ToDictionaryAsync(
                x => x.Id,
                cancellationToken
            );
        var accounts = await _db.QueryAll<Account>()
            .Where(x => accountIds.Contains(x.Id))
            .ToDictionaryAsync(
                x => x.Id,
                cancellationToken
            );
        var apps = await _db.QueryAll<BusinessApplication>()
            .Where(x => appIds.Contains(x.Id))
            .ToDictionaryAsync(
                x => x.Id,
                cancellationToken
            );
        var technicalPlatforms = await _db.QueryAll<TechnicalPlatform>()
            .Where(x => technicalPlatformIds.Contains(x.Id))
            .ToDictionaryAsync(
                x => x.Id,
                cancellationToken
            );
        var permissions = await _db.QueryAll<TechnicalPermission>()
            .Where(x => permissionIds.Contains(x.Id))
            .ToDictionaryAsync(
                x => x.Id,
                cancellationToken
            );

        var items = itemsRaw.Select(item => new
        {
            id = item.PublicId,
            runId = runsRaw.FirstOrDefault(
                run => run.Id == item.CertificationCampaignRunId
            )?.PublicId,
            item.SequenceNumber,
            person = item.PersonId.HasValue
                     && people.TryGetValue(
                         item.PersonId.Value,
                         out var person
                     )
                ? person.FirstName + " " + person.LastName
                : "—",
            account = item.AccountId.HasValue
                      && accounts.TryGetValue(
                          item.AccountId.Value,
                          out var account
                      )
                ? account.Username
                : "—",
            technicalPlatform = item.TechnicalPlatformId.HasValue
                                && technicalPlatforms.TryGetValue(
                                    item.TechnicalPlatformId.Value,
                                    out var technicalPlatform
                                )
                ? technicalPlatform.Name
                : "—",
            application = item.BusinessApplicationId.HasValue
                          && apps.TryGetValue(
                              item.BusinessApplicationId.Value,
                              out var app
                          )
                ? app.Name
                : "—",
            permission = item.TechnicalPermissionId.HasValue
                         && permissions.TryGetValue(
                             item.TechnicalPermissionId.Value,
                             out var permission
                         )
                ? permission.Name
                : "—",
            item.Criticality,
            item.AccessComparisonResult,
            item.EvaluationExplanation,
            item.EvidencePackageItemReference
        }).ToList();
        var runs = runsRaw.Select(run => new
        {
            id = run.PublicId,
            run.RunNumber,
            run.Status,
            run.TriggerSource,
            run.ScheduledOccurrenceAt,
            run.StartedAt,
            run.FinishedAt,
            run.TotalItems,
            run.EvaluatedCount,
            run.NotEvaluableCount,
            run.CompliantCount,
            run.MissingCount,
            run.ExcessCount,
            run.OrphanCount,
            run.ForbiddenCount,
            run.EvidenceStatus,
            run.VerifiedAt,
            run.VerificationComment,
            canVerify = string.Equals(
                run.Status,
                CertificationCampaignRunStatuses.PendingVerification,
                StringComparison.Ordinal
            ) && actor is { HasActiveIdentity: true } && (
                administrator
                || actor.PersonId.HasValue && actor.PersonId == run.OwnerPersonIdSnapshot
            ),
            rowVersion = Convert.ToBase64String(run.RowVersion)
        }).ToArray();
        var companyId = campaign.CompanyId.HasValue
            ? await _db.QueryAll<Company>()
                .Where(x => x.Id == campaign.CompanyId.Value)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var ownerPersonId = campaign.OwnerPersonId.HasValue
            ? await _db.QueryAll<Person>()
                .Where(x => x.Id == campaign.OwnerPersonId.Value)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var sourceCampaignId = campaign.SourceCertificationCampaignId.HasValue
            ? await _db.QueryAll<CertificationCampaign>()
                .Where(x => x.Id == campaign.SourceCertificationCampaignId.Value)
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(
            _db,
            new[]
            {
                campaign
            },
            cancellationToken
        );
        var campaignResponse = new
        {
            id = campaign.PublicId,
            campaign.CreationRequestId,
            campaign.Code,
            campaign.Name,
            campaign.Description,
            campaign.Type,
            campaign.ScopeJson,
            campaign.Status,
            campaign.StartDate,
            campaign.EndDate,
            cronExpression = campaign.Schedule,
            campaign.RecurrenceFrequency,
            campaign.RecurrenceWeekDay,
            campaign.RecurrenceDayMode,
            campaign.RecurrenceDayOfMonth,
            campaign.RecurrenceWeekOrdinal,
            campaign.RecurrenceMonthInterval,
            campaign.RecurrenceMonth,
            campaign.RecurrenceStartLocal,
            campaign.RecurrenceEndLocalDate,
            campaign.RecurrenceMaxOccurrences,
            campaign.RecurrenceRevision,
            campaign.RecurrenceGeneratedOccurrences,
            campaign.RecurrenceStatus,
            campaign.NextOccurrenceAt,
            companyId,
            ownerPersonId,
            sourceCertificationCampaignId = sourceCampaignId,
            campaign.VersionNumber,
            campaign.LastExecutedAt,
            campaign.LastExecutionStatus,
            campaign.LastExecutionSummaryJson,
            campaign.EvaluationVersion,
            campaign.CreatedAt,
            createdBy = AuditActorPublicIdResolver.PublicId(
                campaign.CreatedBySysUserId,
                auditUsers
            ),
            campaign.UpdatedAt,
            updatedBy = AuditActorPublicIdResolver.PublicId(
                campaign.UpdatedBySysUserId,
                auditUsers
            ),
            campaign.DeletedAt,
            deletedBy = AuditActorPublicIdResolver.PublicId(
                campaign.DeletedBySysUserId,
                auditUsers
            ),
            campaign.IsDeleted,
            rowVersion = Convert.ToBase64String(campaign.RowVersion)
        };
        var events = await _db.Query<CertificationCampaignEvent>()
            .Where(x => x.CertificationCampaignId == campaign.Id)
            .OrderBy(x => x.OccurredAt)
            .Select(x => new CertificationCampaignEventPublicResponse(
                campaign.PublicId,
                x.CertificationCampaignRunId.HasValue
                    ? _db.QueryAll<CertificationCampaignRun>()
                        .Where(run => run.Id == x.CertificationCampaignRunId.Value)
                        .Select(run => (Guid?)run.PublicId)
                        .FirstOrDefault()
                    : null,
                x.OccurredAt,
                x.Stage,
                x.Level,
                x.Message,
                x.DetailsJson
            ))
            .ToListAsync(cancellationToken);
        var accessDeviations = await _publicProjectionService.ProjectPublicAccessDeviations(
                _db.QueryAll<AccessDeviation>()
                    .Where(x => !x.IsDeleted && x.CertificationCampaignId == campaign.Id)
                    .OrderByDescending(x => x.CreatedAt)
            )
            .ToListAsync(cancellationToken);

        return new
        {
            campaign = campaignResponse,
            runs,
            items,
            events,
            remediationEnabled = false,
            accessDeviations
        };
    }
}
