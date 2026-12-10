using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessPolicyExceptionLifecycleService
{
    public Task<UseCaseResponse> UpdateAsync(Guid id, PutAccessPolicyExceptionRequest request, CancellationToken cancellationToken = default)
        => EditAsync(id, _ => request, cancellationToken);

    public Task<UseCaseResponse> PatchAsync(Guid id, JsonElement payload, CancellationToken cancellationToken = default)
        => EditAsync(id, current => PartialUpdateContract<PutAccessPolicyExceptionRequest>.Apply(current,
            PartialUpdateContract<PutAccessPolicyExceptionRequest>.Read(payload, ConsoleUpdateExecution.Json),
            ConsoleUpdateExecution.Json), cancellationToken);

    private Task<UseCaseResponse> EditAsync(Guid id, Func<PutAccessPolicyExceptionRequest, PutAccessPolicyExceptionRequest> build,
        CancellationToken cancellationToken)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            var entity = await _db.AccessPolicyExceptions.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id, ct);
            if (entity is null || entity.IsDeleted) return UseCaseResponse.NotFound("No se encontró la excepción de acceso.");
            var before = Editable(entity);
            var request = build(before);
            ConsoleUpdateExecution.Validate(request, entity.RowVersion);
            request.Justification = request.Justification.Trim();
            var intent = PartialUpdateContract<PutAccessPolicyExceptionRequest>.Describe(before, request, ConsoleUpdateExecution.Json);
            var proposed = AccessPolicyExceptionImpactService.Copy(entity);
            proposed.Justification = request.Justification;
            proposed.ExpiresAt = request.ExpiresAt;
            proposed.RowVersion = request.RowVersion;
            return await RequestChangeCoreAsync(id, proposed, null, intent, ct, request.OperationReason);
        }, cancellationToken);

    private static PutAccessPolicyExceptionRequest Editable(AccessPolicyException entity) => new()
    {
        Justification = entity.Justification.Trim(), ExpiresAt = entity.ExpiresAt, RowVersion = entity.RowVersion
    };

    private static bool HasValidUpdateMetadata(ExecutionQueueItem task, AccessPolicyExceptionChangeSnapshot before,
        AccessPolicyExceptionChangeSnapshot after)
    {
        if (after.BaseRowVersion is null || after.UpdateIntent is not { } intent || before.Id != after.Id
            || before.CertificationCampaignId != after.CertificationCampaignId
            || before.CertificationItemId != after.CertificationItemId || before.AccessDeviationId != after.AccessDeviationId
            || after.ApprovedBySysUserId is not null || after.Status != "Active") return false;
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (!payload.RootElement.TryGetProperty("baseRowVersion", out var version) || version.ValueKind != JsonValueKind.String
            || version.GetString() != after.BaseRowVersion || !payload.RootElement.TryGetProperty("updateIntent", out var storedIntent)
            || storedIntent.ValueKind != JsonValueKind.Object) return false;
        var stored = storedIntent.Deserialize<UpdateIntent>(ConsoleUpdateExecution.Json);
        if (intent.RequestedProperties is null || intent.ChangedProperties is null
            || stored?.RequestedProperties is null || stored.ChangedProperties is null) return false;
        var expected = PartialUpdateContract<PutAccessPolicyExceptionRequest>.Describe(
            new() { Justification = before.Justification, ExpiresAt = before.ExpiresAt },
            new() { Justification = after.Justification, ExpiresAt = after.ExpiresAt }, ConsoleUpdateExecution.Json);
        return intent.RequestedProperties.Count > 0
            && intent.RequestedProperties.Distinct(StringComparer.Ordinal).Count() == intent.RequestedProperties.Count
            && intent.RequestedProperties.All(x => expected.RequestedProperties.Contains(x, StringComparer.Ordinal))
            && intent.ChangedProperties.All(x => intent.RequestedProperties.Contains(x, StringComparer.Ordinal))
            && intent.ChangedProperties.SequenceEqual(expected.ChangedProperties, StringComparer.Ordinal)
            && intent.RequestedProperties.SequenceEqual(stored.RequestedProperties, StringComparer.Ordinal)
            && intent.ChangedProperties.SequenceEqual(stored.ChangedProperties, StringComparer.Ordinal);
    }
}
