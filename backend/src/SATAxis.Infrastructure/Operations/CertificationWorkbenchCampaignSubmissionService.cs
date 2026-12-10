using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceState;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCampaignSubmissionService
{
    private readonly IApplicationDataSession _db;
    private readonly CertificationWorkbenchScopeBuilder _scopeBuilder;
    private readonly CertificationWorkbenchCampaignOwnerService _campaignOwnerService;
    private readonly ISystemTimeZoneProvider _systemTimeZone;
    private readonly ICurrentSysUserService _currentSysUser;

    internal CertificationWorkbenchCampaignSubmissionService(
        IApplicationDataSession db,
        CertificationWorkbenchScopeBuilder scopeBuilder,
        CertificationWorkbenchCampaignOwnerService campaignOwnerService,
        ISystemTimeZoneProvider systemTimeZone,
        ICurrentSysUserService currentSysUser
    )
    {
        _db = db;
        _scopeBuilder = scopeBuilder;
        _campaignOwnerService = campaignOwnerService;
        _systemTimeZone = systemTimeZone;
        _currentSysUser = currentSysUser;
    }

    internal async Task<CertificationWorkbenchCampaignSubmissionPreparation> PrepareAsync(
        JsonElement payload,
        string missingConnectorMessage,
        CancellationToken cancellationToken
    )
    {
        var scope = await _scopeBuilder.BuildAsync(
            payload,
            cancellationToken
        );
        var validationError = CertificationWorkbenchResolvedScopeValidator.Validate(scope);
        if (validationError is not null)
        {
            return new CertificationWorkbenchCampaignSubmissionPreparation(
                null,
                null,
                UseCaseResponse.BadRequest(validationError)
            );
        }
        if (scope.Connectors.Count == 0)
        {
            return new CertificationWorkbenchCampaignSubmissionPreparation(
                null,
                null,
                UseCaseResponse.BadRequest(missingConnectorMessage)
            );
        }

        var ownerValidationError = await _campaignOwnerService.ValidateOwnerPersonAsync(
            payload,
            requireActiveSysUser: true,
            cancellationToken
        );
        if (ownerValidationError is not null)
        {
            return new CertificationWorkbenchCampaignSubmissionPreparation(
                null,
                null,
                UseCaseResponse.BadRequest(ownerValidationError)
            );
        }

        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var dateValidationError = CertificationWorkbenchCampaignDateValidator.Validate(
            payload,
            systemTimeZone
        );
        if (dateValidationError is not null)
        {
            return new CertificationWorkbenchCampaignSubmissionPreparation(
                null,
                null,
                UseCaseResponse.BadRequest(dateValidationError)
            );
        }

        var ownership = await _campaignOwnerService.ResolveCampaignOwnershipAsync(
            payload,
            scope,
            cancellationToken
        );
        if (ownership.Error is not null)
        {
            return new CertificationWorkbenchCampaignSubmissionPreparation(
                null,
                null,
                ownership.Error
            );
        }

        return new CertificationWorkbenchCampaignSubmissionPreparation(
            scope,
            ownership,
            null
        );
    }

    internal async Task<CertificationWorkbenchCampaignCreationResult> CreateAsync(
        JsonElement payload,
        ScopeResult scope,
        CertificationWorkbenchCampaignMode mode,
        CertificationWorkbenchCampaignOwnership ownership,
        CertificationCampaign? sourceCampaign,
        CancellationToken cancellationToken,
        bool inert = false,
        bool reserveDraft = false
    )
    {
        var requestedName = StringProp(payload, "campaignName");
        if (requestedName is { Length: > 256 })
            return new CertificationWorkbenchCampaignCreationResult(null, false,
                UseCaseResponse.BadRequest("El nombre de la campaña admite hasta 256 caracteres."));
        var requestId = GuidProp(
            payload,
            "requestId"
        );
        if (!requestId.HasValue
            || requestId == Guid.Empty)
        {
            return new CertificationWorkbenchCampaignCreationResult(
                null,
                false,
                UseCaseResponse.BadRequest("Falta el identificador de la solicitud. Volvé a abrir el formulario antes de guardar o ejecutar.")
            );
        }
        var definition = JsonNode.Parse(payload.GetRawText())!.AsObject();
        definition.Remove("operationReason");
        definition.Remove("reason");
        definition.Remove("sourceCampaignId");
        var definitionJson = definition.ToJsonString();
        var existing = await _db.QueryAll<CertificationCampaign>()
            .FirstOrDefaultAsync(
                x => x.CreationRequestId == requestId.Value,
                cancellationToken
            );
        if (existing is not null)
        {
            if (existing.CreationPending && !reserveDraft)
                return new CertificationWorkbenchCampaignCreationResult(null, false,
                    UseCaseResponse.Conflict("El alta del borrador aún no se aplicó. Revisá su ficha en Tareas de cambios."));
            var sameDefinition = JsonNode.DeepEquals(JsonNode.Parse(existing.ScopeJson), definition);
            if (!sameDefinition)
            {
                var originalEvent = await _db.Query<CertificationCampaignEvent>().Where(x => x.CertificationCampaignId == existing.Id)
                    .OrderBy(x => x.Id).Select(x => x.DetailsJson).FirstOrDefaultAsync(cancellationToken);
                if (!string.IsNullOrWhiteSpace(originalEvent))
                {
                    using var evidence = JsonDocument.Parse(originalEvent);
                    sameDefinition = evidence.RootElement.TryGetProperty("requestJson", out var requestEvidence)
                        && requestEvidence.GetString() == payload.GetRawText();
                }
            }
            var sameRequest = sameDefinition
                && existing.CompanyId == ownership.CompanyId
                && existing.OwnerPersonId == ownership.OwnerPersonId
                && existing.SourceCertificationCampaignId == sourceCampaign?.Id;
            return sameRequest
                ? new CertificationWorkbenchCampaignCreationResult(
                    existing,
                    false,
                    null
                )
                : new CertificationWorkbenchCampaignCreationResult(
                    null,
                    false,
                    UseCaseResponse.Conflict("El identificador de la solicitud ya fue utilizado con otra configuración. Volvé a abrir el formulario.")
                );
        }

        var campaignCount = await _db.QueryAll<CertificationCampaign>().CountAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var scheduled = mode == CertificationWorkbenchCampaignMode.ScheduleOnce;
        var recurring = mode == CertificationWorkbenchCampaignMode.Recurring;
        var draftDefinition = mode == CertificationWorkbenchCampaignMode.Draft;
        var draft = draftDefinition || inert;
        var recurringConfiguration = IsRecurringPayload(payload);
        var recurrence = recurring
            || (
                draft
                && recurringConfiguration
            )
                ? CertificationWorkbenchRecurrenceDefinitionReader.Read(payload).Definition
                : null;
        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var firstOccurrence = recurrence is null
            ? null
            : CertificationRecurrenceSchedule.GetOccurrence(
                recurrence,
                1,
                systemTimeZone
            );
        DateTimeOffset? startAt = draft
            ? null
            : recurring
                ? firstOccurrence!.OccursAtUtc
                : scheduled
                    ? DateProp(
                        payload,
                        "startAt",
                        systemTimeZone
                    ) ?? now
                    : now;
        var campaignCode = NewNumber("CRT", campaignCount);
        var namePrefix = draftDefinition ? "Borrador de certificación"
            : scheduled ? "Certificación programada" : "Certificación";
        var generatedName = $"{namePrefix} {scope.Name}";
        // El alcance completo permanece en Description y ScopeJson.
        if (generatedName.Length > 256) generatedName = $"{namePrefix} {campaignCode}";
        var campaign = new CertificationCampaign
        {
            Code = campaignCode,
            CreationRequestId = requestId.Value,
            Name = requestedName ?? generatedName,
            Description = StringProp(
                payload,
                "description"
            ) ?? $"Campaña de certificación con población organizativa y frontera técnica explícitas. Alcance: {scope.Name}.",
            Type = scope.Definition?.Orientation ?? "OrganizationalToTechnical",
            ScopeJson = definitionJson,
            Status = draft
                ? CertificationCampaignStatuses.Draft
                : CertificationCampaignStatuses.Scheduled,
            StartDate = startAt,
            CompanyId = ownership.CompanyId,
            OwnerPersonId = ownership.OwnerPersonId,
            SourceCertificationCampaignId = sourceCampaign?.Id,
            VersionNumber = sourceCampaign is null
                ? 1
                : sourceCampaign.VersionNumber + 1,
            Schedule = draft
                ? "Draft"
                : recurring
                    ? "Recurring"
                    : scheduled
                        ? "Once"
                        : "RunNow",
            EvaluationVersion = CertificationEvaluationVersions.Current
        };
        if (recurring && !inert)
        {
            ApplyRecurrence(
                campaign,
                recurrence!,
                firstOccurrence!,
                shouldIncrementRevision: true
            );
        }
        else if (draft && mode != CertificationWorkbenchCampaignMode.RunNow)
        {
            ApplyDraftRecurrenceConfiguration(
                campaign,
                payload
            );
        }

        campaign.CreationPending = reserveDraft;
        _db.Add(campaign);
        if (reserveDraft)
        {
            await _db.SaveChangesAsync(cancellationToken);
            return new CertificationWorkbenchCampaignCreationResult(campaign, true, null);
        }
        _db.Add(new CertificationCampaignEvent
        {
            CertificationCampaign = campaign,
            Stage = sourceCampaign is not null
                ? "Cloned"
                : draft
                    ? "Draft"
                    : recurring
                        ? "RecurrenceActivated"
                        : scheduled
                            ? "Scheduled"
                            : "Queued",
            Level = "Information",
            Message = sourceCampaign is not null
                ? $"Nueva versión creada desde la campaña {sourceCampaign.Code}, sin modificar su historia."
                : draft
                    ? "Campaña guardada como borrador sin ejecución ni programación."
                    : $"Campaña {(recurring ? "recurrente" : scheduled ? "programada" : "encolada")} para captura y evaluación por SATAxis Worker. Plataformas: {scope.Connectors.Count}.",
            DetailsJson = JsonSerializer.Serialize(new
            {
                actor = _currentSysUser.Username,
                correlationId = _currentSysUser.CorrelationId,
                requestJson = payload.GetRawText(),
                sourceCampaignId = sourceCampaign?.PublicId,
                versionNumber = campaign.VersionNumber,
                values = CampaignEditSnapshot(campaign)
            })
        });
        await _db.SaveChangesAsync(cancellationToken);
        return new CertificationWorkbenchCampaignCreationResult(
            campaign,
            true,
            null
        );
    }

    private static string NewNumber(
        string prefix,
        int count
    )
    {
        return $"{prefix}-{DateTimeOffset.UtcNow:yyyyMMdd}-{count + 1:0000}";
    }
}
