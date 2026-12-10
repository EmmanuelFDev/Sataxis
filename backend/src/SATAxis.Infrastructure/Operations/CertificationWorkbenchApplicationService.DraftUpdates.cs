using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService
{
    private static readonly JsonSerializerOptions DraftUpdateJson = new(JsonSerializerDefaults.Web)
        { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public Task<UseCaseResponse> UpdateDraftAsync(Guid id, JsonElement payload, CancellationToken cancellationToken)
        => ExecuteDraftUpdateAsync(id, _ =>
        {
            UpdateJsonMembers.RejectDuplicates(payload, StringComparer.OrdinalIgnoreCase);
            return payload.Deserialize<PutCertificationCampaignDraftRequest>(DraftUpdateJson)
                ?? throw new JsonException("El contrato del borrador no es válido.");
        }, cancellationToken);

    public Task<UseCaseResponse> PatchDraftAsync(Guid id, JsonElement payload, CancellationToken cancellationToken = default)
        => ExecuteDraftUpdateAsync(id, current => PartialUpdateContract<PutCertificationCampaignDraftRequest>.Apply(current,
            PartialUpdateContract<PutCertificationCampaignDraftRequest>.Read(payload, DraftUpdateJson), DraftUpdateJson), cancellationToken);

    private async Task<UseCaseResponse> ExecuteDraftUpdateAsync(Guid id,
        Func<PutCertificationCampaignDraftRequest, PutCertificationCampaignDraftRequest> build, CancellationToken cancellationToken)
    {
        try
        {
            return await ExecuteDraftTransactionAsync(ct => UpdateDraftCoreAsync(id, build, ct), cancellationToken);
        }
        catch (ResourceVersionConflictException) { return UseCaseResponse.Conflict("El borrador cambió. Recargue la campaña antes de guardar."); }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException) { return UseCaseResponse.Conflict("El borrador cambió. Recargue la campaña antes de guardar."); }
        catch (ValidationException exception) { return UseCaseResponse.BadRequest(exception.Message); }
        catch (JsonException) { return UseCaseResponse.BadRequest("La edición del borrador contiene propiedades o valores no admitidos."); }
        catch (ArgumentException) { return UseCaseResponse.BadRequest("El alcance o la configuración del borrador no son válidos."); }
    }

    private async Task<PutCertificationCampaignDraftRequest> ReadDraftUpdateAsync(CertificationCampaign campaign, CancellationToken ct)
    {
        // Sólo se proyectan miembros del contrato propio; metadatos del alta y de ejecución no son editables.
        var stored = JsonNode.Parse(campaign.ScopeJson)!.AsObject();
        var editable = JsonSerializer.SerializeToNode(new PutCertificationCampaignDraftRequest(), DraftUpdateJson)!.AsObject();
        foreach (var name in editable.Select(x => x.Key).ToArray())
            if (stored.TryGetPropertyValue(name, out var value)) editable[name] = value?.DeepClone();
        editable["campaignName"] = campaign.Name.Trim();
        editable["description"] = campaign.Description.Trim().Length == 0 ? null : campaign.Description.Trim();
        editable["ownerPersonId"] = await _db.Query<Person>().Where(x => x.Id == campaign.OwnerPersonId)
            .Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(ct);
        editable["rowVersion"] = Convert.ToBase64String(campaign.RowVersion);
        editable.Remove("operationReason");
        return editable.Deserialize<PutCertificationCampaignDraftRequest>(DraftUpdateJson)!;
    }

    private static string MergeDraftUpdate(string storedJson, PutCertificationCampaignDraftRequest request)
    {
        var stored = JsonNode.Parse(storedJson)!.AsObject();
        var changed = JsonSerializer.SerializeToNode(request, DraftUpdateJson)!.AsObject();
        changed.Remove("rowVersion");
        changed.Remove("operationReason");
        foreach (var field in changed) stored[field.Key] = field.Value?.DeepClone();
        stored["scheduleType"] = request.ExecutionMode == "Recurring" ? "Recurring" : request.ExecutionMode == "ScheduleOnce" ? "Once" : null;
        return stored.ToJsonString();
    }

    private static bool EquivalentDraftScopes(CertificationScopeDefinition? before, CertificationScopeDefinition after)
    {
        var proposed = ScopeForComparison(CertificationScopeDefinitionParser.NormalizeAndValidate(after, rejectDuplicateIds: true));
        if (before is null) return false;
        try { return JsonNode.DeepEquals(ScopeForComparison(CertificationScopeDefinitionParser.NormalizeAndValidate(before)), proposed); }
        catch (ValidationException) { return false; }
    }

    private static JsonNode? ScopeForComparison(CertificationScopeDefinition scope)
    {
        return JsonSerializer.SerializeToNode(scope with
        {
            OrganizationalSelection = scope.OrganizationalSelection with
            {
                Dimensions = scope.OrganizationalSelection.Dimensions!.Select(dimension => dimension with
                {
                    IncludedIds = dimension.IncludedIds!.Order().ToArray(),
                    ExcludedIds = dimension.ExcludedIds!.Order().ToArray()
                }).ToArray()
            },
            TechnicalSelection = scope.TechnicalSelection with
            {
                Dimensions = scope.TechnicalSelection.Dimensions!.Select(dimension => dimension with
                {
                    IncludedIds = dimension.IncludedIds!.Order().ToArray(),
                    ExcludedIds = dimension.ExcludedIds!.Order().ToArray()
                }).ToArray()
            }
        }, DraftUpdateJson);
    }
}
