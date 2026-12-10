using SATAxis.Application.Auth;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using System.Data;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Application.Persistence;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Infrastructure.Querying;
using SATAxis.Application.Operations;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Infrastructure.Services;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceState;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService : ICertificationWorkbenchApplicationService
{
    private readonly IApplicationDataSession _db;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService? _tasks;
    private readonly IResourcePermissionEvaluator? _permissions;
    private readonly IExecutionQueueService _queue;
    private readonly ISystemTimeZoneProvider _systemTimeZone;
    private readonly CertificationWorkbenchCampaignEditorService _campaignEditorService;
    private readonly CertificationWorkbenchCatalogService _catalogService;
    private readonly CertificationWorkbenchCampaignQueryService _campaignQueryService;
    private readonly CertificationWorkbenchCurrentActorResolver _currentActorResolver;
    private readonly CertificationWorkbenchExpectedAccessResolver _expectedAccessResolver;
    private readonly CertificationWorkbenchPublicProjectionService _publicProjectionService;
    private readonly CertificationWorkbenchScopeBuilder _scopeBuilder;
    private readonly CertificationWorkbenchScopeEntityLoader _scopeEntityLoader;
    private readonly CertificationWorkbenchCampaignOwnerService _campaignOwnerService;
    private readonly CertificationWorkbenchCampaignAccessService _campaignAccessService;
    private readonly CertificationWorkbenchCampaignQueueService _campaignQueueService;
    private readonly CertificationWorkbenchCampaignSubmissionService _campaignSubmissionService;
    private readonly CertificationWorkbenchOneTimeSchedulingService _oneTimeSchedulingService;
    private readonly CertificationWorkbenchRecurrenceControlService _recurrenceControlService;
    private readonly CertificationWorkbenchRecurrenceSchedulingService _recurrenceSchedulingService;
    private readonly CertificationWorkbenchRunVerificationService _runVerificationService;

    public CertificationWorkbenchApplicationService(
        IApplicationDataSession db,
        IAgileGovernanceStore agile,
        IExecutionQueueService queue,
        ICertificationScopeResolver scopeResolver,
        IEffectiveAccessCalculationService effectiveAccess,
        ICurrentSysUserService currentSysUser,
        IAuditWriter audit,
        ISystemTimeZoneProvider? systemTimeZone = null,
        IAccessChangeTaskApplicationService? tasks = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _tasks = tasks;
        _permissions = permissions;
        _queue = queue;
        _expectedAccessResolver = new CertificationWorkbenchExpectedAccessResolver(
            db,
            effectiveAccess
        );
        _catalogService = new CertificationWorkbenchCatalogService(
            db,
            agile,
            _expectedAccessResolver
        );
        _currentActorResolver = new CertificationWorkbenchCurrentActorResolver(
            db,
            currentSysUser
        );
        _campaignAccessService = new CertificationWorkbenchCampaignAccessService(
            db,
            currentSysUser,
            _currentActorResolver,
            permissions: permissions
        );
        _campaignOwnerService = new CertificationWorkbenchCampaignOwnerService(
            db,
            currentSysUser,
            _currentActorResolver,
            permissions
        );
        _campaignQueueService = new CertificationWorkbenchCampaignQueueService(
            db,
            queue
        );
        _runVerificationService = new CertificationWorkbenchRunVerificationService(
            db,
            currentSysUser,
            _campaignAccessService
        );
        _publicProjectionService = new CertificationWorkbenchPublicProjectionService(db);
        _campaignQueryService = new CertificationWorkbenchCampaignQueryService(
            db,
            _currentActorResolver,
            _publicProjectionService
        );
        var campaignEditorReferenceLoader = new CertificationWorkbenchCampaignEditorReferenceLoader(
            db,
            scopeResolver
        );
        var editableScopeDefinitionBuilder = new CertificationWorkbenchEditableScopeDefinitionBuilder(
            scopeResolver
        );
        var legacyScopeSelectionResolver = new CertificationWorkbenchLegacyScopeSelectionResolver(db);
        var organizationalPopulationResolver = new CertificationWorkbenchOrganizationalPopulationResolver(
            db
        );
        var legacyAccountScopeLoader = new CertificationWorkbenchLegacyAccountScopeLoader(
            db,
            agile,
            _expectedAccessResolver,
            organizationalPopulationResolver
        );
        var legacyScopePopulationLoader = new CertificationWorkbenchLegacyScopePopulationLoader(
            db,
            _expectedAccessResolver
        );
        _scopeEntityLoader = new CertificationWorkbenchScopeEntityLoader(db);
        _scopeBuilder = new CertificationWorkbenchScopeBuilder(
            scopeResolver,
            legacyScopeSelectionResolver,
            legacyAccountScopeLoader,
            legacyScopePopulationLoader,
            _scopeEntityLoader
        );
        _currentSysUser = currentSysUser;
        _audit = audit;
        _systemTimeZone = systemTimeZone ?? new SystemTimeZoneProvider(db);
        _campaignEditorService = new CertificationWorkbenchCampaignEditorService(
            editableScopeDefinitionBuilder,
            campaignEditorReferenceLoader,
            _systemTimeZone
        );
        var campaignSchedulingScopeValidator = new CertificationWorkbenchCampaignSchedulingScopeValidator(
            _scopeBuilder,
            _campaignOwnerService
        );
        _campaignSubmissionService = new CertificationWorkbenchCampaignSubmissionService(
            db,
            _scopeBuilder,
            _campaignOwnerService,
            _systemTimeZone,
            currentSysUser
        );
        var recurrenceRequestValidator = new CertificationWorkbenchRecurrenceRequestValidator(
            _systemTimeZone
        );
        _recurrenceSchedulingService = new CertificationWorkbenchRecurrenceSchedulingService(
            db,
            currentSysUser,
            recurrenceRequestValidator,
            _campaignAccessService,
            _campaignQueueService,
            campaignSchedulingScopeValidator
        );
        _oneTimeSchedulingService = new CertificationWorkbenchOneTimeSchedulingService(
            db,
            _systemTimeZone,
            currentSysUser,
            _campaignAccessService,
            _campaignQueueService,
            campaignSchedulingScopeValidator
        );
        _recurrenceControlService = new CertificationWorkbenchRecurrenceControlService(
            db,
            _systemTimeZone,
            currentSysUser,
            _campaignAccessService,
            _campaignQueueService
        );
    }


    public async Task<UseCaseResponse> GetSummaryAsync(
        CancellationToken cancellationToken
    )
    {
        return UseCaseResponse.Ok(new
        {
            campaigns = await _db.Query<CertificationCampaign>().CountAsync(cancellationToken),
            items = await _db.Query<CertificationItem>().CountAsync(cancellationToken),
            accessDeviations = await _db.Query<AccessDeviation>().CountAsync(cancellationToken),
            remediationEnabled = false
        });
    }

    public async Task<UseCaseResponse> GetCatalogAsync(
        CancellationToken cancellationToken
    )
    {
        return await _catalogService.GetAsync(cancellationToken);
    }

    public async Task<UseCaseResponse> PreviewAsync(
        JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        var scope = await _scopeBuilder.BuildAsync(
            payload,
            cancellationToken
        );
        var scopeType = scope.Definition?.Orientation ?? "CertificationScopeDefinition";
        var originType = scope.Definition?.Orientation == CertificationScopeOrientations.TechnicalToOrganizational ? "Technical" : "Organizational";
        var validationError = CertificationWorkbenchResolvedScopeValidator.Validate(scope);
        if (validationError is not null)
        {
            return UseCaseResponse.BadRequest(validationError);
        }
        var primaryPositionNames = await _scopeEntityLoader.LoadPrimaryPositionNamesAsync(
            scope.PersonIds, DateTimeOffset.UtcNow, cancellationToken);
        return UseCaseResponse.Ok(
            CertificationWorkbenchPreviewProjector.Project(
                scope,
                scopeType,
                originType,
                primaryPositionNames
            )
        );
    }

    public Task<UseCaseResponse> SaveDraftAsync(JsonElement payload, CancellationToken cancellationToken)
        => ExecuteDraftTransactionAsync(ct => SaveDraftCoreAsync(payload, ct), cancellationToken);

    private async Task<UseCaseResponse> SaveDraftCoreAsync(
        JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        string? operationReason;
        OperationReasonRequirements reasonRequirements;
        try
        {
            reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(GovernanceDb,
                [new(nameof(CertificationCampaign), ExecutionOperationTypes.Create)], false, cancellationToken);
            operationReason = OperationReasonRules.NormalizeAndValidate(
                OperationReasonRules.ReadMetadata(payload), reasonRequirements.EffectiveMode);
        }
        catch (ValidationException exception) { return UseCaseResponse.BadRequest(exception.Message); }
        var scope = await _scopeBuilder.BuildAsync(
            payload,
            cancellationToken
        );
        var validationError = CertificationWorkbenchResolvedScopeValidator.Validate(scope);
        if (validationError is not null)
        {
            return UseCaseResponse.BadRequest(validationError);
        }
        var ownerValidationError = await _campaignOwnerService.ValidateOwnerPersonAsync(
            payload,
            requireActiveSysUser: false,
            cancellationToken
        );
        if (ownerValidationError is not null)
        {
            return UseCaseResponse.BadRequest(ownerValidationError);
        }
        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var dateValidationError = CertificationWorkbenchCampaignDateValidator.Validate(
            payload,
            systemTimeZone
        );
        if (dateValidationError is not null)
        {
            return UseCaseResponse.BadRequest(dateValidationError);
        }
        var ownership = await _campaignOwnerService.ResolveCampaignOwnershipAsync(
            payload,
            scope,
            cancellationToken
        );
        if (ownership.Error is not null)
        {
            return ownership.Error;
        }

        var creation = await _campaignSubmissionService.CreateAsync(
            payload,
            scope,
            CertificationWorkbenchCampaignMode.Draft,
            ownership,
            null,
            cancellationToken, reserveDraft: DraftSubmissionKey.HasValue
        );
        if (creation.Error is not null)
        {
            return creation.Error;
        }
        var campaign = creation.Campaign!;
        if (DraftSubmissionKey is Guid key && campaign.CreationPending)
            return await RegisterDraftAsync(campaign, null, payload, null, scope, operationReason, key, cancellationToken);
        if (creation.Created)
        {
            await _audit.WriteCapturedOperationReasonAsync("CreateCampaignDraft", nameof(CertificationCampaign),
                campaign.PublicId, newValues: CampaignEditSnapshot(campaign),
                justification: operationReason ?? string.Empty,
                required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: cancellationToken);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(GovernanceDb, campaign, [ExecutionOperationTypes.Create], cancellationToken);
        }
        return UseCaseResponse.Ok(new
        {
            message = creation.Created
                ? "La campaña fue guardada como borrador. No se envió ningún trabajo al Worker."
                : "La solicitud ya había sido procesada. Se devolvió el mismo borrador sin crear un duplicado.",
            campaign = new { id = campaign.PublicId, campaign.Code, campaign.Name, campaign.Status },
            scope = new { scope.Name, persons = scope.Persons.Count, accounts = scope.Accounts.Count, applications = scope.BusinessApplications.Count, connectors = scope.Connectors.Count }
        });
    }

    public async Task<UseCaseResponse> GetDraftForEditAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var campaign = await _db.Query<CertificationCampaign>()
            .FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (campaign is null)
        {
            return UseCaseResponse.NotFound();
        }
        var authorizationError = await _campaignAccessService.ValidateManageAccessAsync(
            campaign,
            cancellationToken
        );
        if (authorizationError is not null)
        {
            return authorizationError;
        }
        var governedOperations = await _campaignQueryService.GetGovernedOperationsAsync(
            campaign,
            cancellationToken);
        var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(CertificationCampaign),
            new Dictionary<long, Guid> { [campaign.Id] = campaign.PublicId },
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [campaign.Id] = governedOperations }, cancellationToken);
        var hasPendingChange = governedOperations.Any(operation => operation.BlocksEntityOperations && !operation.AllowsProfileEdit);

        return await _campaignEditorService.BuildResponseAsync(
            campaign,
            canEdit: campaign.Status == CertificationCampaignStatuses.Draft && !hasPendingChange,
            cloneOnly: false,
            governedOperations,
            cancellationToken, pending.GetValueOrDefault(campaign.Id) ?? []
        );
    }

    public async Task<UseCaseResponse> GetCampaignForCloneAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var campaign = await _db.Query<CertificationCampaign>()
            .FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (campaign is null)
        {
            return UseCaseResponse.NotFound();
        }
        var authorizationError = await _campaignAccessService.ValidateManageAccessAsync(
            campaign,
            cancellationToken
        );
        if (authorizationError is not null)
        {
            return authorizationError;
        }
        var mutationBlock = await _campaignQueueService.ValidateCampaignMutationAsync(
            campaign.Id,
            cancellationToken
        );
        if (mutationBlock is not null)
        {
            return mutationBlock;
        }
        var governedOperations = await _campaignQueryService.GetGovernedOperationsAsync(campaign, cancellationToken);
        var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(CertificationCampaign),
            new Dictionary<long, Guid> { [campaign.Id] = campaign.PublicId },
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [campaign.Id] = governedOperations }, cancellationToken);
        return await _campaignEditorService.BuildResponseAsync(
            campaign,
            canEdit: false,
            cloneOnly: true,
            governedOperations,
            cancellationToken, pending.GetValueOrDefault(campaign.Id) ?? []
        );
    }

    private async Task<UseCaseResponse> UpdateDraftCoreAsync(
        Guid id,
        Func<PutCertificationCampaignDraftRequest, PutCertificationCampaignDraftRequest> build,
        CancellationToken cancellationToken
    )
    {
        var campaign = await _db.Query<CertificationCampaign>()
            .FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (campaign is null)
        {
            return UseCaseResponse.NotFound();
        }
        var authorizationError = await _campaignAccessService.ValidateManageAccessAsync(
            campaign,
            cancellationToken
        );
        if (authorizationError is not null)
        {
            return authorizationError;
        }
        var mutationBlock = await _campaignQueueService.ValidateCampaignMutationAsync(
            campaign.Id,
            cancellationToken, checkLocalAtRegistration: DraftSubmissionKey.HasValue
        );
        if (mutationBlock is not null)
        {
            return mutationBlock;
        }
        if (!string.Equals(campaign.Status, CertificationCampaignStatuses.Draft, StringComparison.OrdinalIgnoreCase))
        {
            return UseCaseResponse.Conflict("Sólo se pueden editar campañas en estado Borrador. Las campañas programadas o ejecutadas conservan su configuración histórica.");
        }

        var before = await ReadDraftUpdateAsync(campaign, cancellationToken);
        var request = build(before);
        ConsoleUpdateExecution.Validate(request, campaign.RowVersion);
        request.CampaignName = request.CampaignName.Trim();
        request.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        if (request.RequestedProperties?.Contains("scopeDefinition") != false
            && EquivalentDraftScopes(before.ScopeDefinition, request.ScopeDefinition))
            request.ScopeDefinition = before.ScopeDefinition;
        var intent = PartialUpdateContract<PutCertificationCampaignDraftRequest>.Describe(before, request, DraftUpdateJson);
        var payload = JsonSerializer.SerializeToElement(request, DraftUpdateJson);

        var scope = await _scopeBuilder.BuildAsync(
            payload,
            cancellationToken
        );
        var validationError = CertificationWorkbenchResolvedScopeValidator.Validate(scope);
        if (validationError is not null)
        {
            return UseCaseResponse.BadRequest(validationError);
        }
        var ownerValidationError = await _campaignOwnerService.ValidateOwnerPersonAsync(
            payload,
            requireActiveSysUser: false,
            cancellationToken
        );
        if (ownerValidationError is not null)
        {
            return UseCaseResponse.BadRequest(ownerValidationError);
        }
        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var dateValidationError = CertificationWorkbenchCampaignDateValidator.Validate(
            payload,
            systemTimeZone
        );
        if (dateValidationError is not null)
        {
            return UseCaseResponse.BadRequest(dateValidationError);
        }
        var ownership = await _campaignOwnerService.ResolveCampaignOwnershipAsync(
            payload,
            scope,
            cancellationToken
        );
        if (ownership.Error is not null)
        {
            return ownership.Error;
        }

        if (intent.ChangedProperties.Count == 0)
            return UseCaseResponse.Ok(new { message = "El borrador no contiene cambios.", unchanged = true,
                campaign = new { id = campaign.PublicId, rowVersion = campaign.RowVersion } });

        var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(GovernanceDb,
            [new(nameof(CertificationCampaign), ExecutionOperationTypes.UpdateAttributes)], false, cancellationToken);
        var operationReason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonRequirements.EffectiveMode);
        if (DraftSubmissionKey is Guid key)
        {
            var proposed = (CertificationCampaign)GovernanceDb.Entry(campaign).CurrentValues.ToObject();
            if (intent.ChangedProperties is [var field] && field is "campaignName" or "description")
            {
                RequireDraftOwner(campaign, ownership);
                SetDraftLabel(proposed, request, field);
            }
            else SetDraftFields(proposed, request, payload, scope.Definition?.Orientation, ownership);
            return await RegisterDraftAsync(campaign, proposed, payload, null, scope, operationReason, key, cancellationToken, intent);
        }
        var now = DateTimeOffset.UtcNow;
        var previousValues = CampaignEditSnapshot(campaign);
        var noticeBefore = await CatalogResponsibilityNotice.ReadAsync(GovernanceDb, campaign, cancellationToken);
        SetDraftFields(campaign, request, payload, scope.Definition?.Orientation, ownership);
        campaign.UpdatedAt = now;
        _db.Update(campaign);
        _db.Add(new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            Stage = "DraftUpdated",
            Level = "Information",
            Message = $"Borrador actualizado sin ejecución ni programación. Alcance: {scope.Name}.",
            DetailsJson = JsonSerializer.Serialize(new
            {
                actor = _currentSysUser.Username,
                correlationId = _currentSysUser.CorrelationId,
                previous = previousValues,
                current = CampaignEditSnapshot(campaign),
                updateIntent = intent,
                baseRowVersion = Convert.ToBase64String(request.RowVersion)
            })
        });

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteCapturedChangeAsync(
            "CertificationCampaignDraftUpdated",
            nameof(CertificationCampaign),
            campaign.PublicId,
            previousValues,
            CampaignEditSnapshot(campaign),
            new { updateIntent = intent, baseRowVersion = Convert.ToBase64String(request.RowVersion) },
            justification: operationReason ?? string.Empty,
            required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
            cancellationToken: cancellationToken);

        await CatalogResponsibilityNotice.CaptureAppliedAsync(GovernanceDb, campaign, [ExecutionOperationTypes.UpdateAttributes], cancellationToken, before: noticeBefore);
        return UseCaseResponse.Ok(new
        {
            message = "Los cambios del borrador fueron guardados. No se envió ningún trabajo al Worker.",
            campaign = new
            {
                id = campaign.PublicId,
                campaign.Code,
                campaign.Name,
                campaign.Description,
                campaign.Status,
                rowVersion = Convert.ToBase64String(campaign.RowVersion)
            },
            scope = new { scope.Name, persons = scope.Persons.Count, accounts = scope.Accounts.Count, applications = scope.BusinessApplications.Count, connectors = scope.Connectors.Count }
        });
    }

    public Task<UseCaseResponse> CloneAsDraftAsync(Guid id, JsonElement payload, CancellationToken cancellationToken)
        => ExecuteDraftTransactionAsync(ct => CloneAsDraftCoreAsync(id, payload, ct), cancellationToken);

    private async Task<UseCaseResponse> CloneAsDraftCoreAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        string? operationReason;
        OperationReasonRequirements reasonRequirements;
        try
        {
            reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(GovernanceDb,
                [new(nameof(CertificationCampaign), ExecutionOperationTypes.Create)], false, cancellationToken);
            operationReason = OperationReasonRules.NormalizeAndValidate(
                OperationReasonRules.ReadMetadata(payload), reasonRequirements.EffectiveMode);
        }
        catch (ValidationException exception) { return UseCaseResponse.BadRequest(exception.Message); }
        var sourceCampaign = await _db.Query<CertificationCampaign>()
            .FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (sourceCampaign is null)
        {
            return UseCaseResponse.NotFound();
        }
        var authorizationError = await _campaignAccessService.ValidateManageAccessAsync(
            sourceCampaign,
            cancellationToken
        );
        if (authorizationError is not null)
        {
            return authorizationError;
        }

        var expectedRowVersion = StringProp(payload, "rowVersion");
        if (expectedRowVersion is null)
        {
            return UseCaseResponse.BadRequest("Falta la versión de la campaña de origen. Volvé a abrirla antes de crear una nueva versión.");
        }
        if (!string.Equals(expectedRowVersion, Convert.ToBase64String(sourceCampaign.RowVersion), StringComparison.Ordinal))
        {
            return UseCaseResponse.Conflict("La campaña de origen fue modificada por otro usuario. Volvé a abrirla antes de crear una nueva versión.");
        }

        var scope = await _scopeBuilder.BuildAsync(
            payload,
            cancellationToken
        );
        var validationError = CertificationWorkbenchResolvedScopeValidator.Validate(scope);
        if (validationError is not null)
        {
            return UseCaseResponse.BadRequest(validationError);
        }
        var ownerValidationError = await _campaignOwnerService.ValidateOwnerPersonAsync(
            payload,
            requireActiveSysUser: false,
            cancellationToken
        );
        if (ownerValidationError is not null)
        {
            return UseCaseResponse.BadRequest(ownerValidationError);
        }
        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var dateValidationError = CertificationWorkbenchCampaignDateValidator.Validate(
            payload,
            systemTimeZone
        );
        if (dateValidationError is not null)
        {
            return UseCaseResponse.BadRequest(dateValidationError);
        }
        var ownership = await _campaignOwnerService.ResolveCampaignOwnershipAsync(
            payload,
            scope,
            cancellationToken
        );
        if (ownership.Error is not null)
        {
            return ownership.Error;
        }

        var creation = await _campaignSubmissionService.CreateAsync(
            payload,
            scope,
            CertificationWorkbenchCampaignMode.Draft,
            ownership,
            sourceCampaign,
            cancellationToken, reserveDraft: DraftSubmissionKey.HasValue
        );
        if (creation.Error is not null)
        {
            return creation.Error;
        }
        var clone = creation.Campaign!;
        if (DraftSubmissionKey is Guid key && clone.CreationPending)
            return await RegisterDraftAsync(clone, null, payload, sourceCampaign, scope, operationReason, key, cancellationToken);
        if (creation.Created)
        {
            await _audit.WriteCapturedOperationReasonAsync(
                "CertificationCampaignCloned",
                nameof(CertificationCampaign),
                clone.PublicId,
                oldValues: CampaignEditSnapshot(sourceCampaign),
                newValues: CampaignEditSnapshot(clone),
                justification: operationReason ?? string.Empty,
                required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: cancellationToken);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(GovernanceDb, clone, [ExecutionOperationTypes.Create], cancellationToken,
                factTitle: SATAxis.Application.Notifications.NotificationEventTitles.Named("Campaña de Certificación", clone.Name) + " clonada");
        }

        return UseCaseResponse.Created(new
        {
            message = creation.Created
                ? $"Se creó la versión {clone.VersionNumber} como borrador. La campaña original no fue modificada."
                : $"La solicitud ya había sido procesada. Se devolvió la versión {clone.VersionNumber} sin crear un duplicado.",
            campaign = new
            {
                id = clone.PublicId,
                clone.Code,
                clone.Name,
                clone.Status,
                clone.VersionNumber,
                sourceCampaignId = sourceCampaign.PublicId,
                rowVersion = Convert.ToBase64String(clone.RowVersion)
            }
        });
    }




    public async Task<UseCaseResponse> VerifyRunAsync(
        Guid runId,
        JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        var request = _runVerificationService.ReadRequest(payload);
        if (request.Error is not null)
        {
            return request.Error;
        }
        if (!_currentSysUser.SysUserPublicId.HasValue)
        {
            return UseCaseResponse.Forbidden("No se pudo identificar al Usuario del Sistema que verifica la Ejecución.");
        }

        var comment = request.Comment!;
        var expectedRowVersion = request.ExpectedRowVersion!;
        object? previousValues = null;
        object? currentValues = null;
        Guid? verifiedRunPublicId = null;
        var response = await _db.ExecuteTransactionAsync(async ct =>
        {
            var context = await _runVerificationService.LoadContextAsync(
                runId,
                ct
            );
            if (context.Error is not null)
            {
                return context.Error;
            }

            var run = context.Run!;
            var campaign = context.Campaign!;
            if (string.Equals(run.Status, CertificationCampaignRunStatuses.Verified, StringComparison.Ordinal))
            {
                return UseCaseResponse.Ok(new
                {
                    message = "La Ejecución ya estaba verificada. No se registró una segunda verificación.",
                    run = new
                    {
                        id = run.PublicId,
                        run.RunNumber,
                        run.Status,
                        run.VerifiedAt,
                        run.VerificationComment
                    }
                });
            }
            if (!string.Equals(run.Status, CertificationCampaignRunStatuses.PendingVerification, StringComparison.Ordinal))
            {
                return UseCaseResponse.Conflict("Sólo se puede verificar una Ejecución que terminó técnicamente y está Pendiente de verificación.");
            }
            if (!_runVerificationService.MatchesExpectedRowVersion(
                run,
                expectedRowVersion
            ))
            {
                return UseCaseResponse.Conflict("La Ejecución fue modificada. Actualizá el detalle antes de verificar.");
            }

            var sealedPackageId = await _db.Query<CertificationEvidencePackage>()
                .Where(x => x.CertificationCampaignRunId == run.Id
                    && x.Status == "Sealed"
                    && x.PackageNumber.StartsWith("CERT-EVID-"))
                .Select(x => (Guid?)x.PublicId)
                .FirstOrDefaultAsync(ct);
            if (!sealedPackageId.HasValue)
            {
                return UseCaseResponse.Conflict("La Ejecución todavía no tiene su paquete automático de evidencias sellado.");
            }
            var itemReferencePrefix = $"evidence-package:{sealedPackageId.Value}/item:";
            var referencedItems = await _db.Query<CertificationItem>()
                .CountAsync(x => x.CertificationCampaignRunId == run.Id
                    && x.EvidencePackageItemReference.StartsWith(itemReferencePrefix), ct);
            if (referencedItems != run.TotalItems)
            {
                return UseCaseResponse.Conflict("La Ejecución todavía no tiene todas las referencias de evidencia.");
            }

            var hasNewerRun = await _db.Query<CertificationCampaignRun>().AnyAsync(
                x => x.CertificationCampaignId == campaign.Id
                    && (x.StartedAt > run.StartedAt
                        || x.StartedAt == run.StartedAt && x.Id > run.Id),
                ct
            );
            previousValues = _runVerificationService.Snapshot(run);
            var now = DateTimeOffset.UtcNow;
            run.Status = CertificationCampaignRunStatuses.Verified;
            run.VerifiedBySysUserId = context.ActorSysUserId!.Value;
            run.VerifiedAt = now;
            run.VerificationComment = comment;
            run.UpdatedAt = now;
            if (!hasNewerRun)
            {
                campaign.LastExecutionStatus = CertificationCampaignRunStatuses.Verified;
                if (string.IsNullOrWhiteSpace(campaign.RecurrenceStatus)
                    || string.Equals(campaign.RecurrenceStatus, CertificationCampaignRecurrenceStatuses.Completed, StringComparison.Ordinal)
                    || string.Equals(campaign.RecurrenceStatus, CertificationCampaignRecurrenceStatuses.Cancelled, StringComparison.Ordinal))
                {
                    campaign.Status = CertificationCampaignStatuses.Completed;
                }
                campaign.UpdatedAt = now;
                _db.Update(campaign);
            }

            _db.Update(run);
            _db.Add(new CertificationCampaignEvent
            {
                CertificationCampaignId = campaign.Id,
                CertificationCampaignRunId = run.Id,
                Stage = "RunVerified",
                Level = "Information",
                Message = $"La Ejecución {run.RunNumber} recibió aprobación mediante verificación.",
                DetailsJson = JsonSerializer.Serialize(new
                {
                    actor = _currentSysUser.Username,
                    correlationId = _currentSysUser.CorrelationId,
                    runId = run.PublicId,
                    verifiedAt = now,
                    comment
                })
            });
            await _db.SaveChangesAsync(ct);
            verifiedRunPublicId = run.PublicId;
            currentValues = _runVerificationService.Snapshot(run);
            return UseCaseResponse.Ok(new
            {
                message = "La Ejecución fue verificada y quedó registrada para auditoría.",
                run = new
                {
                    id = run.PublicId,
                    run.RunNumber,
                    run.Status,
                    run.VerifiedAt,
                    run.VerificationComment,
                    rowVersion = Convert.ToBase64String(run.RowVersion)
                }
            });
        },
        cancellationToken);

        if (verifiedRunPublicId.HasValue)
        {
            await _audit.WriteAsync(
                "CertificationCampaignRunVerified",
                nameof(CertificationCampaignRun),
                verifiedRunPublicId,
                oldValues: previousValues,
                newValues: currentValues,
                justification: comment,
                cancellationToken: cancellationToken
            );
        }

        return response;
    }


    public Task<UseCaseResponse> RunAsync(JsonElement payload, CancellationToken cancellationToken)
        => CreateAndActivateCampaignAsync(payload, runNow: true, cancellationToken);

    public Task<UseCaseResponse> ScheduleAsync(JsonElement payload, CancellationToken cancellationToken)
        => CreateAndActivateCampaignAsync(payload, runNow: false, cancellationToken);

    public async Task<UseCaseResponse> GetCampaignsAsync(
        CancellationToken cancellationToken
    )
    {
        var query = _db.Query<CertificationCampaign>();
        var actor = await _currentActorResolver.ResolveAsync(cancellationToken);
        var manageWithinCompany = await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.ManageWithinCompany, cancellationToken);
        var manageAcrossCompanies = await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.ManageAcrossCompanies, cancellationToken);
        if (!await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.ReadAcrossCompanies, cancellationToken))
        {
            if (actor is null || !actor.CompanyId.HasValue)
            {
                return UseCaseResponse.Forbidden("Tu Usuario del Sistema debe estar asociado a una Identidad activa con Empresa para consultar campañas.");
            }
            query = query.Where(x => x.CompanyId == actor.CompanyId);
            if (!manageWithinCompany && !manageAcrossCompanies)
            {
                query = query.Where(x => x.OwnerPersonId == actor.PersonId);
            }
        }

        var campaigns = await _campaignQueryService.GetCampaignsAsync(
            query,
            await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.Delete, cancellationToken),
            cancellationToken, campaign => CanManageListedCampaign(campaign, actor, manageWithinCompany, manageAcrossCompanies)
        );
        return UseCaseResponse.Ok(campaigns);
    }

    public async Task<UseCaseResponse> GetCampaignDetailAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var campaign = await _db.QueryAll<CertificationCampaign>().FirstOrDefaultAsync(
            x => x.PublicId == id && !x.CreationPending,
            cancellationToken
        );
        if (campaign is null)
        {
            return UseCaseResponse.NotFound();
        }
        var authorizationError = await _campaignAccessService.ValidateCompanyAccessAsync(
            campaign,
            cancellationToken
        );
        if (authorizationError is not null)
        {
            return authorizationError;
        }

        try
        {
            var detail = await _campaignQueryService.GetCampaignDetailAsync(
                campaign, await _campaignAccessService.HasPermissionAsync(CertificationCampaignRunPermissions.VerifyOtherVerifiers, cancellationToken), cancellationToken);
            return UseCaseResponse.Ok(detail);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("could not be translated", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("No se pudo consultar el detalle de la Campaña. La consulta de datos no pudo completarse.", ex);
        }
    }

    public async Task<UseCaseResponse> GetAccessDeviationsAsync(
        CancellationToken cancellationToken
    )
    {
        var accessDeviations = await _publicProjectionService.ProjectPublicAccessDeviations(
                _db.Query<AccessDeviation>().OrderByDescending(x => x.CreatedAt).Take(100)
            )
            .ToListAsync(cancellationToken);
        return UseCaseResponse.Ok(accessDeviations);
    }



}
