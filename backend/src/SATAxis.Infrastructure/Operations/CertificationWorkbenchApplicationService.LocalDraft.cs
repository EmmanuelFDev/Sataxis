using SATAxis.Application.Auth;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceState;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService
{
    private Guid? DraftSubmissionKey => LocalModelChangeCatalog.SubmissionKey(_tasks);
    private sealed record DraftSubmission(ModelChangeRequest Request, CertificationCampaign Campaign,
        ScopeResult Scope, Guid? SourceCampaignId, bool Replay = false);
    private sealed record DraftCommand(JsonElement Input, Guid? Source, string? SourceVersion, string[]? ScopeRoles = null,
        bool? ManageAcrossCompanies = null);

    // Sólo las facultades de alcance comprobadas al proponer. El voto no transfiere permisos al solicitante.
    private sealed record DraftActor(long? SysUserId, Guid? SysUserPublicId, string Username,
        IReadOnlyList<string> Roles, string CorrelationId) : ICurrentSysUserService
    {
        public string IpAddress => string.Empty;
        public string UserAgent => string.Empty;
        public string RequestPath => string.Empty;
        public string HttpMethod => string.Empty;
    }

    private static void SetDraftFields(CertificationCampaign campaign, PutCertificationCampaignDraftRequest request,
        JsonElement payload, string? orientation, CertificationWorkbenchCampaignOwnership ownership)
    {
        campaign.Name = request.CampaignName;
        campaign.Description = request.Description ?? string.Empty;
        campaign.Type = orientation ?? "OrganizationalToTechnical";
        campaign.ScopeJson = MergeDraftUpdate(campaign.ScopeJson, request);
        campaign.StartDate = null;
        campaign.CompanyId = ownership.CompanyId;
        campaign.OwnerPersonId = ownership.OwnerPersonId;
        campaign.Schedule = "Draft";
        ApplyDraftRecurrenceConfiguration(campaign, payload);
    }

    private async Task<UseCaseResponse> ExecuteDraftTransactionAsync(Func<CancellationToken, Task<UseCaseResponse>> prepare,
        CancellationToken ct)
    {
        var response = await _db.ExecuteTransactionAsync(async token =>
        {
            if (DraftSubmissionKey.HasValue) await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(GovernanceDb, token);
            return await prepare(token);
        }, ct, IsolationLevel.Serializable);
        if (response.Value is not DraftSubmission accepted) return response;
        var tasks = (AccessChangeTaskApplicationService)_tasks!;
        var request = accepted.Request;
        if (!accepted.Replay && request.Status == ModelChangeRequestStatuses.Accepted)
            request = await tasks.ApplyAtSaveAsync(request, ApplyDraftAsync, ct);
        var task = await tasks.LocalDetailAsync(request, ct);
        var applied = request.Status == ModelChangeRequestStatuses.Applied;
        var campaign = applied ? await GovernanceDb.CertificationCampaigns.AsNoTracking()
            .SingleAsync(x => x.Id == request.EntityId, ct) : accepted.Campaign;
        var result = new
        {
            message = request.Status switch
            {
                ModelChangeRequestStatuses.Applied => "Se guardó el borrador sin programar ni ejecutar la campaña.",
                ModelChangeRequestStatuses.PendingApproval => "La propuesta del borrador quedó pendiente de aprobación.",
                ModelChangeRequestStatuses.Failed => "No se aplicó el borrador. Revisá la ficha en Tareas de cambios.",
                _ => "La propuesta ya tiene una ficha en Tareas de cambios."
            },
            campaign = new { id = campaign.PublicId, campaign.Code, campaign.Name, campaign.Status,
                campaign.Description, campaign.VersionNumber, campaign.RowVersion, campaign.CreationPending, accepted.SourceCampaignId },
            scope = new { accepted.Scope.Name, persons = accepted.Scope.Persons.Count, accounts = accepted.Scope.Accounts.Count,
                applications = accepted.Scope.BusinessApplications.Count, connectors = accepted.Scope.Connectors.Count },
            governedTask = task
        };
        return campaign.SourceCertificationCampaignId.HasValue && request.OperationType == ExecutionOperationTypes.Create
            ? UseCaseResponse.Created(result) : UseCaseResponse.Ok(result);
    }

    private async Task<UseCaseResponse> RegisterDraftAsync(CertificationCampaign campaign, CertificationCampaign? proposed,
        JsonElement payload, CertificationCampaign? source, ScopeResult scope, string? reason, Guid key, CancellationToken ct, UpdateIntent? intent = null)
    {
        var tasks = (AccessChangeTaskApplicationService)_tasks!;
        var create = proposed is null;
        if (create)
        {
            var prior = await ModelChangeAdmissionGuard.OpenRequests(GovernanceDb)
                .Where(x => x.EntityType == nameof(CertificationCampaign) && x.EntityId == campaign.Id)
                .SingleOrDefaultAsync(ct);
            if (prior is not null)
            {
                var actor = await GovernanceDb.SysUsers.AsNoTracking().Where(x => x.Id == prior.RequestedBySysUserId)
                    .Select(x => x.PublicId).SingleAsync(ct);
                return actor == _currentSysUser.SysUserPublicId
                    ? UseCaseResponse.Ok(new DraftSubmission(prior, campaign, scope, source?.PublicId, Replay: true))
                    : UseCaseResponse.Conflict("Ya existe una propuesta para ese borrador.");
            }
        }
        var command = new DraftCommand(payload, source?.PublicId,
            source is null ? null : Convert.ToBase64String(source.RowVersion),
            ManageAcrossCompanies: await _campaignAccessService.HasPermissionAsync(CertificationCampaignPermissions.ManageAcrossCompanies, ct));
        var required = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(CertificationCampaign),
            [create ? ExecutionOperationTypes.Create : ExecutionOperationTypes.UpdateAttributes], ct);
        var request = await tasks.RegisterLocalAsync(campaign, new(nameof(CertificationCampaign), campaign.Id,
            ExecutionQueueTypes.OperationalCatalogLifecycle, create ? ExecutionOperationTypes.Create : ExecutionOperationTypes.UpdateAttributes,
            create ? "Crear borrador de campaña" : "Editar borrador de campaña", reason,
            create ? "{}" : DraftEvidence(campaign), DraftEvidence(proposed ?? campaign), [],
            OperationVariant: "CampaignDraft", ModelDefinitionJson: JsonSerializer.Serialize(command),
            UpdateIntent: intent, BaseRowVersion: Convert.ToBase64String(campaign.RowVersion), RequiredResourcePermissionKeys: required), key, ct);
        return UseCaseResponse.Ok(new DraftSubmission(request, campaign, scope, source?.PublicId));
    }

    private static string DraftEvidence(CertificationCampaign campaign)
        => JsonSerializer.Serialize(new
        {
            campaign.PublicId, campaign.Code, campaign.Name, campaign.Description, campaign.Type,
            campaign.Status, campaign.Schedule, campaign.OwnerPersonId, campaign.CompanyId,
            campaign.VersionNumber, campaign.SourceCertificationCampaignId,
            Scope = JsonSerializer.Deserialize<JsonElement>(campaign.ScopeJson)
        });

    private static void RequireDraftOwner(CertificationCampaign campaign, CertificationWorkbenchCampaignOwnership ownership)
    {
        if (campaign.OwnerPersonId != ownership.OwnerPersonId || campaign.CompanyId != ownership.CompanyId)
            throw new ResourceVersionConflictException("Cambió el responsable o la Empresa del borrador.");
    }

    internal static void SetDraftLabel(CertificationCampaign campaign, PutCertificationCampaignDraftRequest change, string field)
    {
        var scope = JsonNode.Parse(campaign.ScopeJson)!.AsObject();
        if (field == "campaignName")
            scope[field] = campaign.Name = change.CampaignName;
        else if (field == "description")
        {
            campaign.Description = change.Description ?? string.Empty;
            scope[field] = change.Description;
        }
        else throw new InvalidOperationException("El campo requiere la definición completa del borrador.");
        campaign.ScopeJson = scope.ToJsonString();
    }

    // El alcance también conserva los textos del borrador. Sólo puede variar
    // el otro texto, tanto en la ficha como en su copia dentro de Scope.
    internal static void RequireDraftEvidence(string expected, string current, string field)
    {
        static JsonObject Comparable(string json, string sibling, string scopeKey)
        {
            var value = JsonNode.Parse(json)!.AsObject();
            value.Remove(sibling);
            value["Scope"]!.AsObject().Remove(scopeKey);
            return value;
        }
        var (sibling, key) = field switch
        {
            "campaignName" => ("Description", "description"),
            "description" => ("Name", "campaignName"),
            _ => throw new InvalidOperationException("Campo de borrador inválido.")
        };
        if (!JsonNode.DeepEquals(Comparable(expected, sibling, key), Comparable(current, sibling, key)))
            throw new ResourceVersionConflictException("Cambió el alcance, el responsable o el campo aprobado del borrador.");
    }

    internal async Task<string> ApplyDraftAsync(ModelChangeRequest request, CancellationToken ct)
    {
        var db = GovernanceDb;
        var evidence = ModelDefinitionApplication.FromRequest(request);
        using var document = JsonDocument.Parse(request.PayloadJson);
        var root = document.RootElement;
        var data = JsonSerializer.Deserialize<DraftCommand>(root.GetProperty("modelDefinitionJson").GetString()!)!;
        var create = request.OperationType == ExecutionOperationTypes.Create;
        evidence.RequireOperations(root, [create ? ExecutionOperationTypes.Create : ExecutionOperationTypes.UpdateAttributes]);
        var campaign = await db.CertificationCampaigns.IgnoreQueryFilters().SingleAsync(x => x.Id == request.EntityId && !x.IsDeleted, ct);
        await db.Entry(campaign).ReloadAsync(ct);
        var label = !create && ModelFieldDelta.Enabled(root)
            && root.GetProperty("updateIntent").Deserialize<UpdateIntent>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?.ChangedProperties is [var single] && single is "campaignName" or "description" ? single : null;
        if (label is null) evidence.RequireVersion(campaign.RowVersion);
        else if (!ModelFieldDelta.MatchesProfileContext(db, campaign, root.GetProperty("profileContext").GetString()))
            throw new ResourceVersionConflictException("Cambió la configuración del borrador.");
        if (campaign.CreationPending != create || campaign.Status != CertificationCampaignStatuses.Draft)
            throw new ResourceVersionConflictException("La campaña ya no admite esta operación de borrador.");
        var owner = await db.SysUsers.AsNoTracking().SingleAsync(x => x.Id == request.RequestedBySysUserId && x.IsActive, ct);
        var actor = new DraftActor(owner.Id, owner.PublicId, owner.Username, [], request.CorrelationId);
        var payload = data.Input;
        var scope = await _scopeBuilder.BuildAsync(payload, ct);
        var resolver = new CertificationWorkbenchCampaignOwnerService(_db, actor,
            new CertificationWorkbenchCurrentActorResolver(_db, actor), approvedAcrossCompanies:
                data.ManageAcrossCompanies ?? data.ScopeRoles?.Any(role =>
                    role is SysRoleCodes.SuperAdministrator or SysRoleCodes.IamAdministrator) == true);
        var validation = CertificationWorkbenchResolvedScopeValidator.Validate(scope)
            ?? await resolver.ValidateOwnerPersonAsync(payload, false, ct)
            ?? CertificationWorkbenchCampaignDateValidator.Validate(payload, await _systemTimeZone.GetAsync(ct));
        if (validation is not null) throw new ResourceVersionConflictException(validation);
        var ownership = await resolver.ResolveCampaignOwnershipAsync(payload, scope, ct);
        if (ownership.Error is not null) throw new ResourceVersionConflictException("Cambió el alcance o responsable de la campaña.");
        CertificationCampaign? source = null;
        if (data.Source is Guid id)
        {
            source = await db.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.PublicId == id, ct);
            UpdateVersion.RequireMatch(data.SourceVersion!, source.RowVersion);
            if (source.Id != campaign.SourceCertificationCampaignId)
                throw new ResourceVersionConflictException("Cambió el origen del borrador.");
        }
        var before = create ? source is null ? null : CampaignEditSnapshot(source) : CampaignEditSnapshot(campaign);
        var prior = create ? null : await CatalogResponsibilityNotice.ReadAsync(db, campaign, ct);
        if (create)
        {
            if (campaign.OwnerPersonId != ownership.OwnerPersonId || campaign.CompanyId != ownership.CompanyId)
                throw new ResourceVersionConflictException("Cambió el responsable del borrador.");
            campaign.CreationPending = false;
        }
        else
        {
            var change = payload.Deserialize<PutCertificationCampaignDraftRequest>(DraftUpdateJson)!;
            if (label is null)
            {
                GovernedModelUpdateIntent.RequireSameJson(DraftEvidence(campaign), evidence.BeforeJson);
                ConsoleUpdateExecution.Validate(change, campaign.RowVersion);
                SetDraftFields(campaign, change, payload, scope.Definition?.Orientation, ownership);
            }
            else
            {
                RequireDraftOwner(campaign, ownership);
                ConsoleUpdateExecution.Validate(change, Convert.FromBase64String(evidence.Version));
                RequireDraftEvidence(evidence.BeforeJson, DraftEvidence(campaign), label);
                SetDraftLabel(campaign, change, label);
            }
            campaign.UpdatedAt = DateTimeOffset.UtcNow;
        }
        if (label is not null) RequireDraftEvidence(evidence.AfterJson, DraftEvidence(campaign), label);
        else GovernedModelUpdateIntent.RequireSameJson(DraftEvidence(campaign), evidence.AfterJson);
        db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id, Stage = !create ? "DraftUpdated" : source is null ? "Draft" : "Cloned",
            Level = "Information", Message = source is not null ? $"Nueva versión creada desde la campaña {source.Code}, sin modificar su historia."
                : create ? "Campaña guardada como borrador sin ejecución ni programación."
                : $"Borrador actualizado sin ejecución ni programación. Alcance: {scope.Name}.",
            DetailsJson = JsonSerializer.Serialize(new { actor = actor.Username, correlationId = request.CorrelationId,
                sourceCampaignId = source?.PublicId, versionNumber = campaign.VersionNumber,
                requestJson = create ? payload.GetRawText() : null, previous = before, current = CampaignEditSnapshot(campaign),
                values = create ? CampaignEditSnapshot(campaign) : null, updateIntent = root.GetProperty("updateIntent"), baseRowVersion = evidence.Version })
        });
        await db.SaveChangesAsync(ct);
        await _audit.WriteOperationReasonAsync(!create ? "CertificationCampaignDraftUpdated" :
            source is null ? "CreateCampaignDraft" : "CertificationCampaignCloned", nameof(CertificationCampaign),
            campaign.PublicId, before, CampaignEditSnapshot(campaign), evidence.OperationReason.Reason, evidence.OperationReason.Context,
            ct, module: "CRT", category: "Certificación");
        await CatalogResponsibilityNotice.CaptureAppliedAsync(db, campaign, [request.OperationType], ct, before: prior,
            factTitle: source is null ? null : SATAxis.Application.Notifications.NotificationEventTitles.Named("Campaña de Certificación", campaign.Name) + " clonada",
            request: request);
        return DraftEvidence(campaign);
    }
}
