using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCampaignEditorService
{
    private readonly CertificationWorkbenchEditableScopeDefinitionBuilder _editableScopeDefinitionBuilder;
    private readonly CertificationWorkbenchCampaignEditorReferenceLoader _campaignEditorReferenceLoader;
    private readonly ISystemTimeZoneProvider _systemTimeZone;

    internal CertificationWorkbenchCampaignEditorService(
        CertificationWorkbenchEditableScopeDefinitionBuilder editableScopeDefinitionBuilder,
        CertificationWorkbenchCampaignEditorReferenceLoader campaignEditorReferenceLoader,
        ISystemTimeZoneProvider systemTimeZone
    )
    {
        _editableScopeDefinitionBuilder = editableScopeDefinitionBuilder;
        _campaignEditorReferenceLoader = campaignEditorReferenceLoader;
        _systemTimeZone = systemTimeZone;
    }

    internal async Task<UseCaseResponse> BuildResponseAsync(
        CertificationCampaign campaign,
        bool canEdit,
        bool cloneOnly,
        IReadOnlyList<GovernedOperationSummaryDto> governedOperations,
        CancellationToken cancellationToken,
        IReadOnlyList<GovernedOperationSummaryDto> pendingOperations
    )
    {
        try
        {
            using var scopeDocument = JsonDocument.Parse(campaign.ScopeJson);
            var storedPayload = scopeDocument.RootElement;
            var editableScopeDefinition = await _editableScopeDefinitionBuilder.BuildAsync(
                storedPayload,
                cancellationToken
            );
            var references = await _campaignEditorReferenceLoader.LoadAsync(
                campaign,
                cancellationToken
            );
            var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
            var storedMode = StringProp(storedPayload, "executionMode");
            var executionMode = "RunNow";
            if (!string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency)
                || string.Equals(storedMode, "Recurring", StringComparison.OrdinalIgnoreCase))
                executionMode = "Recurring";
            else if (string.Equals(campaign.Schedule, "Once", StringComparison.OrdinalIgnoreCase)
                || (!string.Equals(campaign.Schedule, "RunNow", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(storedMode, "ScheduleOnce", StringComparison.OrdinalIgnoreCase)))
                executionMode = "ScheduleOnce";
            // La agenda aplicada puede haber cambiado sin reescribir el alcance histórico.
            // En recurrencias StartDate representa una ocurrencia, no el inicio de la definición.
            var startAt = string.Equals(campaign.Schedule, "Once", StringComparison.OrdinalIgnoreCase)
                ? campaign.StartDate ?? DateProp(storedPayload, "startAt", systemTimeZone)
                : DateProp(storedPayload, "startAt", systemTimeZone);

            return UseCaseResponse.Ok(new
            {
                campaign = new
                {
                    id = campaign.PublicId,
                    campaign.Code,
                    campaign.Name,
                    campaign.Description,
                    campaign.Status,
                    campaign.EndDate,
                    companyId = references.CompanyPublicId,
                    ownerPersonId = references.OwnerPublicId,
                    owner = references.Owner,
                    sourceCampaignId = references.SourceCampaignPublicId,
                    campaign.VersionNumber,
                    executionMode,
                    startAt,
                    recurrenceFrequency = StringProp(
                        storedPayload,
                        "recurrenceFrequency"
                    ) ?? campaign.RecurrenceFrequency,
                    recurrenceWeekDay = StringProp(
                        storedPayload,
                        "recurrenceWeekDay"
                    ) ?? campaign.RecurrenceWeekDay,
                    recurrenceDayMode = StringProp(
                        storedPayload,
                        "recurrenceDayMode"
                    ) ?? campaign.RecurrenceDayMode,
                    recurrenceDayOfMonth = IntProp(
                        storedPayload,
                        "recurrenceDayOfMonth"
                    ) ?? campaign.RecurrenceDayOfMonth,
                    recurrenceWeekOrdinal = StringProp(
                        storedPayload,
                        "recurrenceWeekOrdinal"
                    ) ?? campaign.RecurrenceWeekOrdinal,
                    recurrenceMonthInterval = IntProp(
                        storedPayload,
                        "recurrenceMonthInterval"
                    ) ?? campaign.RecurrenceMonthInterval,
                    recurrenceMonth = IntProp(
                        storedPayload,
                        "recurrenceMonth"
                    ) ?? campaign.RecurrenceMonth,
                    recurrenceStartLocal = StringProp(
                        storedPayload,
                        "recurrenceStartLocal"
                    ) ?? campaign.RecurrenceStartLocal?.ToString(
                        "yyyy-MM-ddTHH:mm",
                        CultureInfo.InvariantCulture
                    ),
                    recurrenceEndLocalDate = StringProp(
                        storedPayload,
                        "recurrenceEndLocalDate"
                    ) ?? campaign.RecurrenceEndLocalDate?.ToString(
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture
                    ),
                    recurrenceMaxOccurrences = IntProp(
                        storedPayload,
                        "recurrenceMaxOccurrences"
                    ) ?? campaign.RecurrenceMaxOccurrences,
                    rowVersion = Convert.ToBase64String(campaign.RowVersion)
                },
                scopeDefinition = editableScopeDefinition,
                canEdit,
                cloneOnly,
                editBlockReason = canEdit || cloneOnly ? null
                    : campaign.Status != CertificationCampaignStatuses.Draft
                        ? "Sólo se pueden editar campañas en estado Borrador. Las campañas programadas o ejecutadas conservan su configuración histórica."
                        : "La campaña tiene un cambio gobernado pendiente y no puede modificarse.",
                governedOperations,
                pendingOperations
            });
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            return UseCaseResponse.Conflict("El borrador no contiene una configuración de alcance válida para editar. Puede conservarlo como evidencia o crear una campaña nueva.");
        }
    }
}
